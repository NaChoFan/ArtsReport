from __future__ import annotations

import ctypes
import json
import os
import sys
from dataclasses import dataclass
from typing import Any

FA_SUCCESS = 0
FA_BUFFER_TOO_SMALL = 3


class NativeCallError(RuntimeError):
    """Native C ABI 调用失败。"""

    def __init__(self, result_code: int, message: str) -> None:
        super().__init__(message)
        self.result_code = result_code


@dataclass
class NativeRenderOptions:
    """HTML 预览和 PDF 导出使用的 Native 渲染选项。"""

    template_file_name: str | None = None
    data_source_name: str | None = None
    parameters: dict[str, str | None] | None = None

    def to_json(self) -> str:
        return _encode_present_options(
            {
                "templateFileName": self.template_file_name,
                "dataSourceName": self.data_source_name,
                "parameters": self.parameters,
            },
        )


@dataclass
class NativePrintOptions:
    """PDF 打印使用的常用 Native 打印选项。"""

    copies: int | None = None
    page_range: str | None = None
    duplex: bool | None = None

    def to_json(self) -> str:
        return _encode_present_options(
            {
                "copies": self.copies,
                "pageRange": self.page_range,
                "duplex": self.duplex,
            },
        )


def _encode_present_options(values: dict[str, Any]) -> str:
    """缺省选项不写null，保留false/0以及参数字典中的显式null，避免覆盖原生强类型默认值。"""
    return json.dumps({key: value for key, value in values.items() if value is not None}, ensure_ascii=False)


class ArtsReportNativeClient:
    """ArtsReport Native 动态库 Python 封装。"""

    def __init__(self, library_path: str | None = None) -> None:
        self._library = ctypes.CDLL(library_path or default_library_name())
        self._configure_functions()

    def get_printers_json(self) -> str:
        return self._read_with_buffer(self._library.fa_get_printers)

    def print_pdf(
        self,
        pdf_path: str,
        printer_name: str | None = None,
        options: NativePrintOptions | dict[str, Any] | None = None,
    ) -> None:
        result = self._library.fa_print_pdf(
            _to_utf8(pdf_path),
            _to_utf8(printer_name),
            _to_utf8(_options_to_json(options)),
        )
        self._raise_if_failed(result)

    def render_preview_html(
        self,
        template_content: str,
        data_json: str | None,
        output_html_path: str,
        options: NativeRenderOptions | dict[str, Any] | None = None,
    ) -> None:
        result = self._library.fa_render_preview_html(
            _to_utf8(template_content),
            _to_utf8(data_json),
            _to_utf8(output_html_path),
            _to_utf8(_options_to_json(options)),
        )
        self._raise_if_failed(result)

    def export_pdf(
        self,
        template_content: str,
        data_json: str | None,
        output_pdf_path: str,
        options: NativeRenderOptions | dict[str, Any] | None = None,
    ) -> None:
        result = self._library.fa_export_pdf(
            _to_utf8(template_content),
            _to_utf8(data_json),
            _to_utf8(output_pdf_path),
            _to_utf8(_options_to_json(options)),
        )
        self._raise_if_failed(result)

    def last_error(self) -> str:
        return self._read_with_buffer(self._library.fa_last_error)

    def _configure_functions(self) -> None:
        self._library.fa_get_printers.argtypes = [ctypes.c_char_p, ctypes.c_int]
        self._library.fa_get_printers.restype = ctypes.c_int
        self._library.fa_print_pdf.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p]
        self._library.fa_print_pdf.restype = ctypes.c_int
        self._library.fa_render_preview_html.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p]
        self._library.fa_render_preview_html.restype = ctypes.c_int
        self._library.fa_export_pdf.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p]
        self._library.fa_export_pdf.restype = ctypes.c_int
        self._library.fa_last_error.argtypes = [ctypes.c_char_p, ctypes.c_int]
        self._library.fa_last_error.restype = ctypes.c_int

    def _read_with_buffer(self, function: Any) -> str:
        size = 4096
        for _ in range(4):
            buffer = ctypes.create_string_buffer(size)
            result = function(buffer, size)
            if result == FA_SUCCESS:
                return buffer.value.decode("utf-8")
            if result != FA_BUFFER_TOO_SMALL:
                self._raise_if_failed(result)
            size *= 2
        self._raise_if_failed(FA_BUFFER_TOO_SMALL)
        return ""

    def _raise_if_failed(self, result: int) -> None:
        if result == FA_SUCCESS:
            return
        message = self.last_error()
        if not message:
            message = f"Native 调用失败，错误码：{result}。"
        raise NativeCallError(result, message)


def default_library_name() -> str:
    if sys.platform.startswith("win"):
        return "ArtsReportPrint.dll"
    if sys.platform == "darwin":
        return "libArtsReportPrint.dylib"
    return "libArtsReportPrint.so"


def _to_utf8(value: str | None) -> bytes | None:
    return None if value is None else value.encode("utf-8")


def _options_to_json(options: NativeRenderOptions | NativePrintOptions | dict[str, Any] | None) -> str | None:
    if options is None:
        return None
    if hasattr(options, "to_json"):
        return options.to_json()
    return json.dumps(options, ensure_ascii=False)

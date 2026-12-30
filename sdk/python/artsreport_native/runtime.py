"""ArtsReport 进程内 C ABI，按部署目录固定一个运行时。"""
from __future__ import annotations

import ctypes as c
import os
import sys
from pathlib import Path
from threading import Lock

from .client import NativeCallError

AR_AOT, AR_JIT, AR_SCRIPTS, AR_DESKTOP = 1, 2, 4, 8
AR_PREVIEW, AR_DESIGN = 1, 2
AR_DESIGN_SAMPLE, AR_TRUSTED_SCRIPT, AR_REUSE_TRUSTED_HOST = 1, 2, 4
AR_PDF, AR_HTML = 1, 2

# intptr_t 与指针同宽。Windows x86 使用 stdcall，其它平台使用默认 C 调用约定。
_SIGNATURES = {
    "ar_capabilities": [],
    "ar_last_error": [c.c_void_p, c.c_int],
    "ar_execute_script": [c.c_char_p, c.c_void_p, c.c_int],
    "ar_dialog": [c.c_void_p, c.c_int, c.c_char_p, c.c_char_p, c.c_int],
    "ar_create": [c.POINTER(c.c_ssize_t)],
    "ar_load": [c.c_ssize_t, c.c_char_p],
    "ar_register_data": [c.c_ssize_t, c.c_char_p, c.c_char_p],
    "ar_set_parameter": [c.c_ssize_t, c.c_char_p, c.c_char_p],
    "ar_set_host_key": [c.c_ssize_t, c.c_char_p],
    "ar_prepare": [c.c_ssize_t, c.c_int],
    "ar_show_dialog": [c.c_ssize_t, c.c_void_p, c.c_int, c.c_int],
    "ar_export_prepared": [c.c_ssize_t, c.c_char_p, c.c_int],
    "ar_print": [c.c_ssize_t, c.c_char_p, c.c_int],
    "ar_destroy": [c.c_ssize_t],
}
_lock = Lock()
_library = None
_graphics = []


def _load(directory: Path) -> c.CDLL:
    global _library
    name = {"win32": "ArtsReport.Runtime.dll", "darwin": "libArtsReport.Runtime.dylib"}.get(
        sys.platform, "libArtsReport.Runtime.so"
    )
    path = (directory / name).resolve()
    with _lock:
        if _library is None:
            loader = c.WinDLL if os.name == "nt" and c.sizeof(c.c_void_p) == 4 else c.CDLL
            library = loader(str(path))
            for symbol, arguments in _SIGNATURES.items():
                function = getattr(library, symbol)
                function.argtypes = arguments
                function.restype = c.c_int
            # Windows 上 Python.exe 通常不在部署目录，AOT 查找图形依赖时需已加载的同版模块。
            if os.name == "nt" and library.ar_capabilities() & AR_AOT:
                for filename in ("libHarfBuzzSharp.dll", "libSkiaSharp.dll"):
                    component = path.with_name(filename)
                    if component.is_file():
                        _graphics.append(c.CDLL(str(component)))
            _library = library  # Native AOT 的模块不能在进程运行期间卸载。
        elif Path(_library._name) != path:
            raise RuntimeError("同一进程不能切换 ArtsReport 运行时。")
        return _library


def _utf8(value: str | None) -> bytes | None:
    if value is None:
        return None
    if "\0" in value:
        raise ValueError("文本包含零字符。")
    return value.encode("utf-8")


class Runtime:
    """从参数、ARTSREPORT_RUNTIME_DIR 或当前目录加载动态库。"""

    def __init__(self, directory: str | Path | None = None):
        self._lib = _load(Path(directory or os.getenv("ARTSREPORT_RUNTIME_DIR") or "."))

    def capabilities(self) -> int:
        flags = self._lib.ar_capabilities()
        if flags <= 0:
            raise NativeCallError(flags, self.last_error() or "无法获取运行时能力。")
        return flags

    def last_error(self) -> str:
        for size in (4096, 65536, 1048576):
            buffer = c.create_string_buffer(size)
            code = self._lib.ar_last_error(buffer, size)
            if code == 0:
                return buffer.value.decode("utf-8")
            if code != 3:
                break
        return ""

    def _check(self, code: int) -> None:
        if code:
            raise NativeCallError(code, self.last_error() or f"ArtsReport 错误码 {code}")

    def execute_script(self, source: str, capacity: int = 65536) -> str:
        """只传入可信 C#。缓冲区不足也不会再次执行。"""
        if not 1 <= capacity <= 0x7FFFFFFF:
            raise ValueError("缓冲区大小超出范围。")
        buffer = c.create_string_buffer(capacity)
        self._check(self._lib.ar_execute_script(_utf8(source), buffer, capacity))
        return buffer.value.decode("utf-8")

    def dialog(self, mode: int, template: str | Path, items_json: str | None = None,
               *, owner: int = 0, flags: int = 0) -> None:
        """快捷窗口入口，设计时可传入尚未创建的模板路径。"""
        self._check(self._lib.ar_dialog(owner, mode, _utf8(os.path.abspath(template)), _utf8(items_json), flags))

    def create(self) -> Report:
        handle = c.c_ssize_t()
        self._check(self._lib.ar_create(c.byref(handle)))
        return Report(self, handle.value)


class Report:
    """独占报表句柄。使用 with runtime.create() 或显式调用 close()。"""

    def __init__(self, runtime: Runtime, handle: int):
        self._runtime = runtime
        self._handle = handle

    def __enter__(self) -> Report:
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def _call(self, name: str, *args) -> None:
        if not self._handle:
            raise RuntimeError("报表已关闭。")
        self._runtime._check(getattr(self._runtime._lib, name)(self._handle, *args))

    def load(self, template: str | Path) -> None:
        self._call("ar_load", _utf8(os.path.abspath(template)))

    def register_data(self, name: str, rows_json: str) -> None:
        self._call("ar_register_data", _utf8(name), _utf8(rows_json))

    def set_parameter(self, name: str, value: str) -> None:
        self._call("ar_set_parameter", _utf8(name), _utf8(value))

    def set_host_key(self, scope: str | None) -> None:
        self._call("ar_set_host_key", _utf8(scope))

    def prepare(self, flags: int = 0) -> None:
        self._call("ar_prepare", flags)

    def show_dialog(self, mode: int, *, owner: int = 0, flags: int = 0) -> None:
        self._call("ar_show_dialog", owner, mode, flags)

    def export_prepared(self, path: str | Path, format: int) -> None:
        self._call("ar_export_prepared", _utf8(os.path.abspath(path)), format)

    def print(self, printer: str | None = None, copies: int = 1) -> None:
        if not 1 <= copies <= 999:
            raise ValueError("打印份数范围为 1 至 999。")
        self._call("ar_print", _utf8(printer), copies)

    def close(self) -> None:
        if self._handle:
            self._call("ar_destroy")
            self._handle = 0

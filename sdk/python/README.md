# Python SDK

Python SDK 使用标准库 `ctypes` 调用 Native C ABI，不需要额外运行时依赖。

## 进程内 AOT 与 JIT

从仓库使用时将 `sdk/python` 加入 `PYTHONPATH`，或用 `python -m pip install ./sdk/python` 安装。设置 `ARTSREPORT_RUNTIME_DIR` 指向可信的运行时目录，默认读取当前目录。一个进程只加载一套实现。

```python
from artsreport_native.runtime import Runtime, AR_HTML

runtime = Runtime()
with runtime.create() as report:
    report.load("hello.artsreport.json")
    report.set_parameter("Caption", "销售清单 · Python")
    report.register_data("Items", '[{"Name":"笔","Quantity":2,"Amount":12}]')
    report.prepare()
    report.export_prepared("sales.html", AR_HTML)
```

`Runtime` 提供 `capabilities`、`last_error`、`dialog`、`execute_script` 和 `create`。报表还可调用 `show_dialog`、`set_host_key`、`print` 和 `close`。窗口应从 UI 线程传入主窗口句柄。脚本只接受可信代码，不会因输出缓冲区不足自动重放。[示例与部署说明](../../demo/Native/Python/README.md)

## 原有 fa_* 示例

```python
from artsreport_native import ArtsReportNativeClient, NativeRenderOptions

client = ArtsReportNativeClient("ArtsReportPrint.dll")
print(client.get_printers_json())

options = NativeRenderOptions(
    template_file_name="invoice.artsreport.json",
    data_source_name="Items",
)
client.render_preview_html(template, data_json, "preview.html", options)
client.export_pdf(template, data_json, "preview.pdf", options)
```

错误会抛出 `NativeCallError`，其中 `result_code` 保存 Native 返回码。

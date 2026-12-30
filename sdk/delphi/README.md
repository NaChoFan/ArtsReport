# Delphi 和 Free Pascal · Windows x64

[ArtsReport.pas](ArtsReport.pas) 通过 `LoadLibraryExW` 和 `GetProcAddress` 绑定 [14 个 C 接口](../c/include/artsreport_runtime.h)。Win64 程序的句柄使用 `NativeInt`，父窗口使用 `HWND`，字符串以 UTF-8 和一个零字节传递。

在应用主线程调用 `RunArtsReport(报表过程)`。它会加载当前进程唯一的运行时，并在调用期间采用 .NET 和 Skia 需要的浮点异常设置，结束后恢复原设置。回调里用 `TArtsReport.Create` 创建报表，在 `finally` 里 `Free`。需要自行管理加载时，在主线程先调用 `LoadArtsReport(绝对目录)`，再在合适的浮点环境里使用 `ArtsApi.ar_*`。请勿在进程内切换运行时、卸载 DLL 或并发使用同一个句柄。

- `Prepare` 默认禁用模板脚本。`ExecuteScript` 仅接受显式提供的可信 C#，输出最多 65535 个 UTF-8 字节。缓冲区不足会抛出异常，请勿重放脚本。
- `ShowDialog(父窗口句柄, AR_PREVIEW)` 在 UI 线程展示模态窗口。设计时额外传入 `AR_DESIGN_SAMPLE` 才能读取已注册的样本。
- `RegisterData` 接收 UTF-8 JSON 对象数组。更换模板或数据后需重新 `Prepare`。导出只写新文件。

构建、部署和示例见 [SalesDelphi](../../demo/Native/Delphi/README.md)。

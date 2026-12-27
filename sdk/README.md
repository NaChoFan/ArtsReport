# ArtsReport 原生 SDK

[公共 C 头文件](c/include/artsreport_native.h) 定义了打印机枚举、PDF 打印、HTML 预览、PDF 导出和错误查询接口。各语言封装和示例都使用这组接口。

| 语言 | 入口 |
| --- | --- |
| C | [调用示例](c/samples/artsreport_native_example.c) |
| Windows C++ | [Report 类](cpp/Report.hpp) 和 [桌面窗口调用](cpp/ProductWindow.cpp) |
| C# | [NativeSdk 工程](csharp/ArtsReport.NativeSdk.csproj) 和 [ArtsReportNativeClient](csharp/Interop/ArtsReportNativeClient.cs) |
| Python 3.9+ | [ctypes 封装](python/artsreport_native/client.py) 和 [预览与导出示例](python/samples/render_preview_and_pdf.py) |
| Node.js | [FFI 封装](node/index.js) 和 [预览与导出示例](node/samples/render-preview-and-pdf.js) |

## 发布动态库

在目标操作系统的源码仓库根目录用 PowerShell 7 运行发布脚本。下面以 Windows x64 为例。

```powershell
./scripts/publish-native.ps1 -RuntimeIdentifier win-x64
```

| 系统 | 运行时标识 | 动态库 |
| --- | --- | --- |
| Windows | `win-x64` | `ArtsReportPrint.dll` |
| Linux | `linux-x64`、`linux-arm64` | `libArtsReportPrint.so` |
| macOS | `osx-x64`、`osx-arm64` | `libArtsReportPrint.dylib` |

输出目录为 `artifacts/native/<运行时标识>/`。部署时保留同目录的原生依赖，并确保库与调用进程的架构一致。Windows C++ 的预览和设计窗口还需要 `DesktopHost`，可参考 [示例包构建说明](../demo/README.md)。

## 用 Python 或 Node.js 导出

从根目录执行对应的一组命令。示例会读取 [发票模板](../samples/templates/invoice.artsreport.json) 和 [商品数据](../samples/data/invoice-items.json)，枚举本机打印机，在 `artifacts/sdk-python/` 或 `artifacts/sdk-node/` 生成 HTML 和 PDF。其他平台请替换动态库路径。

```powershell
$library = (Resolve-Path ./artifacts/native/win-x64/ArtsReportPrint.dll).Path

# Python
python -m pip install ./sdk/python
python ./sdk/python/samples/render_preview_and_pdf.py $library

# Node.js
npm install --prefix ./sdk/node
node ./sdk/node/samples/render-preview-and-pdf.js $library
```

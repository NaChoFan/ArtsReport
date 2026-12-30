# 多语言 C ABI 示例

一张[销售清单](hello.artsreport.json)、[两行商品](items.json)和一个 `Caption` 参数。默认导出 PDF，合计 **5 件、42.00 元**。各语言都直接调用 [同一组 C 接口](../../sdk/c/include/artsreport_runtime.h)。

## 先跑一个示例

在仓库根目录打开 PowerShell 7。下面使用 Windows x64、.NET 8 x64 Runtime 和 Python 3.9+。已有运行目录时可跳过第一行。

```powershell
./scripts/restore-runtime-demos.ps1 -Mode JIT -RuntimeOnly -EnableScripts -OutputDirectory ./artifacts/native-demo
$dir = './artifacts/native-demo/JIT'
./demo/run.ps1 Python -NativeDirectory $dir
./demo/run.ps1 Python -NativeDirectory $dir -Action preview
./demo/run.ps1 Python -NativeDirectory $dir -Action script
```

把 `Python` 换成下表的启动名即可。输出目录打印在终端，每次复制一份模板和数据。设计保存只改这份副本。指定同一个工作目录反复设计或预览时，用 [run-sample.ps1](run-sample.ps1) 的 `-OutputDirectory`。导出遇到同名文件会停止。

| 启动名 | 业务代码 | 准备 |
| --- | --- | --- |
| C | [main.c](C/main.c) | VS 2022 C++ 工具和 Windows SDK，示例 EXE 写入运行目录 |
| CSharp | [Program.cs](CSharp/Program.cs) | .NET SDK 和 MSVC，自动打本地 ArtsReport.NativeSdk NuGet 并发布 Native AOT 宿主 |
| Python | [main.py](Python/main.py) | [Python 3.9+](Python/README.md)，仅用标准库 |
| Node | [main.js](Node/main.js) | [Node.js](Node/README.md)，首次执行 `npm install --prefix sdk/node` |
| Java | [Sales.java](Java/Sales.java) | [JDK 21](Java/README.md)，脚本会启用 FFM 预览接口 |
| Go | [main_windows_amd64.go](Go/main_windows_amd64.go) | [Go 1.21+](Go/README.md)，无第三方模块 |
| Delphi | [SalesDelphi.dpr](Delphi/SalesDelphi.dpr) | [dcc64 或 Free Pascal Win64](Delphi/README.md)，Windows SDK 补齐应用清单 |

[经典易语言](Eyuyan/README.md) 用单独的 x86 JIT 目录，按文档在 IDE 中导入 [DLL 声明](../../sdk/eyuyan/ArtsReport.dll.txt)、[辅助方法](../../sdk/eyuyan/ArtsReport.e.txt)和[销售示例](Eyuyan/SalesEyuyan.e.txt)。编译后可传相同的动作名称。[C++](../Cpp/README.md) 和 [Rust](Rust/README.md) 保留带主窗口的按钮示例。

| 动作 | 结果 |
| --- | --- |
| `pdf` 或 `html` | 绑定数据，分页，导出一个文件 |
| `preview` 或 `design` | 同进程打开预览或 WASM 设计器，关窗后返回。设计器需要 WebView2，只授权本次示例数据 |
| `script` | 执行示例内固定的可信 C# 表达式，输出 `42`，需要启用脚本组件 |
| `print` | **向打印队列实际提交一份报表**，只在明确需要打印时使用 |

## 使用当前源码的两种运行时

上面的快速命令默认还原公开版 preview.9。新版修正了 AOT 在解释器目录外查找图形库、设计器和 ScriptHost 的问题，并允许 WebView2 使用当前用户的可写目录。要从源码获得这些修正，在 PowerShell 7 中运行下面的命令。编译需要仓库指定的 .NET SDK、MSVC 和 Windows SDK。

```powershell
$v = '0.1.0-local.multilang.1'
./scripts/prepare-designer.ps1 -OutputDirectory .artifacts/local-designer
./scripts/pack-runtime.ps1 -Version $v -DesignerRoot .artifacts/local-designer -OutputDirectory .artifacts/local-feed
./scripts/restore-runtime-demos.ps1 -RuntimeOnly -NativeFeed .artifacts/local-feed -NativeRuntimeVersion $v -EnableScripts -OutputDirectory ./artifacts/languages
./demo/run.ps1 Java -NativeDirectory ./artifacts/languages/AOT -Action design
./demo/run.ps1 Go -NativeDirectory ./artifacts/languages/JIT -Action html
```

省略 `-EnableScripts` 可部署无脚本版。要同时编译 C++ 和 Rust 主窗口，可去掉 `-RuntimeOnly`。本地包只替换原生运行时，两种模式都沿用已锁定的设计器资源和选装 ScriptHost。用包内的 SDK 测试时，向 `run-sample.ps1` 传入 `-SdkDirectory`，路径为还原脚本输出的 `tools/sdk`。C# 单独引用 `ArtsReport.NativeSdk`，可用 `-NativeSdkFeed` 指定本地包目录。

控制台没有所有者窗口，传入的 HWND 为 0。要禁用业务主窗并在关闭时恢复，请看 [C++ 和 Rust 的模态示例](../../docs/native-runtime.md)。普通 .NET 宿主可直接使用托管 API。C# 示例将宿主编译成原生程序，JIT 桥可以在该进程中首次启动 CoreCLR。每个进程只加载一套运行库。

## C++ 和 Rust 兼容示例

[从 NuGet 构建 C++ 和 Rust 的进程内模态示例](../../docs/native-runtime.md)。两种模式都支持预览、设计和可选的 C# 脚本。

## 直接启动 Rust 桌面窗口（Windows x64）

在仓库根目录执行以下命令。窗口提供选择文件、设计、预览、打印与静默打印。新电脑的组件准备步骤见 [Rust 桌面示例](Rust/README.md)。

```powershell
cd demo/Native/Rust
cargo run
```

## 控制台导出

两个控制台程序分别读取同一张[销售清单模板](hello.artsreport.json)和两行[商品数据](items.json)，给 `Caption` 传入标题，再生成 HTML 预览与 PDF。程序不打开窗口，也不查询或提交打印任务。需要在窗口中设计和打印时，可参考 [C++ 桌面示例](../Cpp/README.md)。

## 在 Windows x64 上运行

从仓库根目录打开 PowerShell 7。C++ 使用 Visual Studio 2022 的 MSVC x64 工具和 Windows SDK。Rust 使用 Cargo 和 MSVC 工具链，本例用 Rust 1.87 验证。只运行其中一个示例时，按需准备对应工具。

已有原生发布包时，将 `$native` 指向可信的发布目录，跳过发布命令。目录中应同时包含 `ArtsReportPrint.dll`、`libSkiaSharp.dll` 和 `libHarfBuzzSharp.dll`。从源码发布时还需仓库 [global.json](../../global.json) 指定的 .NET SDK。

```powershell
$native = '.artifacts/native-quickstart/win-x64'
./scripts/publish-native.ps1 -RuntimeIdentifier win-x64 -OutputDirectory $native
./demo/Native/run.ps1 -NativeDirectory $native
```

默认每次创建一个新的 `output/sales-时间戳/` 目录。也可传入 `-OutputDirectory`。两种语言各自检查目标文件，如果已存在就停止，保留原文件。

| 源码 | HTML 预览 | PDF | 报表标题 |
| --- | --- | --- | --- |
| [C++](Cpp/main.cpp) | sales-cpp.html | sales-cpp.pdf | 销售清单 · C++ |
| [Rust](Rust/src/main.rs) | sales-rust.html | sales-rust.pdf | 销售清单 · Rust |

只运行一种语言时，可在上述运行命令后加 `-Language Cpp` 或 `-Language Rust`，也可以分别使用统一入口。

```powershell
./demo/run.ps1 Cpp -NativeDirectory $native
./demo/run.ps1 Rust -NativeDirectory $native
```

Cargo 首次运行会按 [Cargo.lock](Rust/Cargo.lock) 还原 `libloading` 和依赖。如果本机 Cargo 镜像不可用，可在新 PowerShell 窗口先执行 `$env:CARGO_HOME = "$PWD/.artifacts/native-quickstart/cargo"`，再运行 Rust 示例。此设置只影响当前进程及其子进程。

## 换成自己的数据

1. 在 `items.json` 中修改商品。每个对象对应一行，`Amount` 是整行金额。原始数据为精装笔记本 2 件共 30 元，中性签字笔 3 件共 12 元，合计 **5 件、42.00 元**。
2. 在 [C++ 代码](Cpp/main.cpp) 的 `SetParameter` 或 [Rust 代码](Rust/src/main.rs) 的 `parameters` 中修改标题。标题只对本次输出生效。
3. 再次运行，打开终端显示的文件。实际接入时可把读取 `items.json` 的步骤替换成序列化业务系统中的商品数组。

C++ 调用 [Report](../../sdk/cpp/Report.hpp) 的 `Load`、`RegisterData`、`SetParameter`、`ExportHtml` 和 `ExportPdf`。Rust 按 [C 头文件](../../sdk/c/include/artsreport_native.h) 动态加载 `fa_render_preview_html` 和 `fa_export_pdf`，传入模板正文、数组正文、输出绝对路径和选项 JSON。四个参数均为以零结尾的 UTF-8 字符串。失败后在当前线程读取 `fa_last_error` 并以非零状态退出。

两个程序都接受三个位置参数，依次是动态库文件路径、输入目录和输出目录。输入目录里需要有 `hello.artsreport.json` 和 `items.json`。例如，已有动态库时，可直接用 Cargo 运行。

```powershell
cargo run --locked --manifest-path demo/Native/Rust/Cargo.toml -- "$native/ArtsReportPrint.dll" demo/Native output/rust-sales
```

Rust 在 Linux 和 macOS 上分别传入对应平台的 `libArtsReportPrint.so` 和 `libArtsReportPrint.dylib`，并确保图形依赖可加载。C++ 示例沿用 Windows SDK。两端的 Windows 回归可执行 [test-sales-demo.ps1](../../tests/native-sdk/test-sales-demo.ps1) 并传入 `-NativeDirectory $native`。

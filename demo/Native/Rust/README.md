# Rust 桌面报表示例

[用 NuGet 版 SDK 构建进程内 AOT 与 JIT 示例](../../../docs/native-runtime.md)。下文为直接从源码启动的兼容流程。

在 Windows x64 上进入本目录，执行以下命令打开窗口。

```powershell
cargo run
```

点 **预览** 就能看到销售清单。两行商品合计 5 件、42.00 元。首次启动把[原模板](../hello.artsreport.json)复制到 `output/hello.artsreport.json`。之后保留你的设计，重启不会覆盖。默认模板的 `Items` 来自 [items.json](../items.json)，打开其他文件时不注入示例数据。输入相对路径时以本目录为准。

| 按钮 | [Rust 事件](src/window.rs) | 操作 |
| --- | --- | --- |
| 选择文件 | `on_select_file` | 打开 JSON、XML 或 FRX 文件，取消保留当前路径 |
| 设计 | `on_design` | 在正式设计器中编辑模板。输入新路径可从空白页开始，保存时才写文件 |
| 预览 | `on_preview` | 重新加载文件并打开预览窗口，可在窗口中导出 PDF |
| 打印 | `on_print` | 打开系统打印对话框，确认后向所选队列提交，取消不打印 |
| 静默打印 | `on_silent_print` | **直接提交一份**。优先使用报表指定的打印机，未指定时使用系统默认打印机 |

启动、选文件、设计和预览均不会自动打印。提交成功后请在打印队列中检查实际进度。

[main.rs](src/main.rs) 区分窗口和命令行入口。[report.rc](report.rc) 定义窗口布局。[report.rs](src/report.rs) 读取模板和数据，[host.rs](src/host.rs) 与 DesktopHost 通信，[native.rs](src/native.rs) 按 C ABI 调用原生打印和导出函数。

## 在新电脑准备报表组件

窗口使用 Rust MSVC 工具链和 Windows SDK。设计与预览需要 .NET 8 桌面运行时、WebView2 及配套的 DesktopHost。打印需要 `ArtsReportPrint.dll`、`libSkiaSharp.dll` 和 `libHarfBuzzSharp.dll`。已有发行包时，把三个 DLL 放在仓库的 `artifacts/native/win-x64/`，完整的宿主放在该目录下的 `DesktopHost/`。

从源码准备时，在仓库根目录使用 [global.json](../../../global.json) 指定的 SDK 执行一次以下命令。示例也能直接找到 DesktopHost 的 Release 构建输出。

```powershell
dotnet build src/ArtsReport.DesktopHost/ArtsReport.DesktopHost.csproj -c Release
./scripts/publish-native.ps1 -RuntimeIdentifier win-x64
```

## 保留命令行导出

指定动态库、输入目录和新输出目录时，[原控制台用法](../README.md)继续生效。下面的命令从本目录运行，只生成 HTML 和 PDF。

```powershell
cargo run -- ../../../artifacts/native/win-x64/ArtsReportPrint.dll .. "output/sales-$(Get-Date -Format yyyyMMdd-HHmmss-fff)"
```

Linux 和 macOS 使用三个参数的导出入口，传入相应平台的原生动态库。

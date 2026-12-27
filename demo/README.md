# ArtsReport 接入示例

## 生成销售清单 PDF

在仓库根目录用 PowerShell 7 运行以下命令。源码构建使用 `global.json` 指定的 .NET SDK。第一次运行会生成本地 NuGet 包，示例包则直接使用随附的包源。

```powershell
./demo/run.ps1 QuickStart
```

控制台会显示新 PDF 的路径。[SalesList.cs](QuickStart/Examples/SalesList.cs) 依次加载 [JSON 模板](QuickStart/hello.artsreport.json)、绑定商品数据、设置标题并导出 PDF。[Program.cs](QuickStart/Program.cs) 负责创建输出目录和文件名。

## 选择宿主

| 应用 | 从根目录运行 | 示例源码 |
| --- | --- | --- |
| ASP.NET Core | `./demo/run.ps1 Web` | [Web 预览和导出](Web/Services/WebReportExamples.cs) |
| WinForms | `./demo/run.ps1 WinForms` | [桌面预览和设计](WinForms/Examples/DesktopReportExamples.cs) |
| WPF | `./demo/run.ps1 Wpf` | [桌面预览和设计](Wpf/Examples/DesktopReportExamples.cs) |
| Avalonia | `./demo/run.ps1 Avalonia` | [桌面预览和设计](Avalonia/Examples/DesktopReportExamples.cs) |
| 命令行 | `./demo/run.ps1 Smoke -Example list` | [按场景查找示例](Examples/README.md) |
| Windows C++ | 从包含原生组件的示例包运行 `Start-Cpp.cmd` | [C++ 调用示例](Cpp/Examples.cpp) 和 [原生 SDK](../sdk/README.md) |

Web 示例默认监听 [127.0.0.1:5188](http://127.0.0.1:5188)。在浏览器或桌面窗口中选择场景，修改参数后点“运行示例”。Windows 上使用 WPF 或 WinForms 设计器需要 WebView2 Runtime。

## 单独运行或批量生成示例

```powershell
./demo/run.ps1 Smoke -Example matrix.html
./demo/run.ps1 Smoke -Example continuation-page.png
./demo/run.ps1 Smoke -Example all
```

单项运行会显示输出路径。`all` 在 `output/examples-<标识>/` 中生成示例文件，全部成功后写入 `index.html`。加密 PDF 示例的默认打开密码为 `demo`。无参数运行 `./demo/run.ps1 Smoke` 可检查 JSON、XML 和 FRX 模板的加载、渲染与保存。

## 构建和发布

修改产品源码后，运行 `./demo/build.ps1 -Configuration Release` 重新打包并编译托管示例。只改示例时，直接构建 `demo/ArtsReport.Demos.slnx` 即可。[公共配置](Directory.Build.props) 从 `demo/packages/Current.props` 读取版本，并将对应的 `demo/packages/<版本>/` 加入 NuGet 源。其他项目使用本地包时请保留完整版本目录，以便还原传递依赖。

在 Windows x64 源码仓库中运行 `./demo/publish.ps1 -SkipCpp` 可发布托管示例。加入 C++ 演示需要 MSVC x64 与 Windows SDK，然后运行以下命令。

```powershell
./scripts/publish-native.ps1 -RuntimeIdentifier win-x64
./demo/publish.ps1 -NativeDirectory ./artifacts/native/win-x64
```

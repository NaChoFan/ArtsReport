# ArtsReport.NativeSdk

原生 C ABI 的 .NET 封装，需单独部署原生库。.NET bindings for the separately deployed native runtime.

## 使用双运行时 C 接口

`NativeReport` 加载显式选定的 ArtsReport.Runtime 动态库。按顺序调用 `Load`、`RegisterData`、`SetParameter`，然后用 `Preview(owner)`、`Design(owner)` 打开窗口，或 `Prepare()` 后导出 PDF 和 HTML。请用 `using` 释放报表。脚本仅对可信输入显式启用，`Print()` 将实际提交打印任务。

同一进程只加载一种实现。C# 双模式示例将宿主发布为 Native AOT，允许 JIT 桥以报表组件的依赖配置启动 CoreCLR。普通 .NET 应用可直接使用下方的托管接口。旧 `ArtsReportNativeClient` 仍使用 ArtsReportPrint 动态库。

## 在 .NET 8 应用中生成第一份 PDF

建议从 `ArtsReport.Integration` 开始。该包自动引用常用引擎模块，普通控制台项目只需安装一个包。

```sh
dotnet new console --framework net8.0 -n MyReport
cd MyReport
dotnet add package ArtsReport.Integration --version 0.1.0-preview.10
```

将以下代码保存为 `Program.cs` 后运行 `dotnet run`，程序会在当前目录写入 `hello.pdf`。

```csharp
using ArtsReport.Integration;
using ArtsReport.Rendering;

const string template = """
{
  "name": "Example",
  "parameters": [{ "name": "Caption", "defaultValue": "Report" }],
  "pages": [{ "name": "Page1", "bands": [{
    "name": "Title", "kind": "ReportTitle", "height": 20,
    "components": [{ "$type": "text", "name": "TitleText", "width": 180,
      "height": 12, "expression": "[Parameters.Caption]" }]
  }] }]
}
""";

using var report = await Report.FromStringAsync(template, "report.artsreport.json");
report.SetParameter("Caption", "Hello ArtsReport");
var pdf = await report.RenderAsync(RenderFormat.Pdf);
await File.WriteAllBytesAsync("hello.pdf", pdf.Content);
```

## 设计已有或新建的报表

在 Avalonia 的 UI 线程调用以下代码。使用 `ArtsReport.Avalonia.Report`，`path` 为应用已校验的模板路径，`dataSet` 由应用提供。WPF 和 WinForms 使用对应桌面包的 `Report`。

```csharp
using var report = new ArtsReport.Avalonia.Report();
await report.LoadOrCreateAsync(path);
report.RegisterData(dataSet, "Sales", enableAllTables: true);
await report.DesignAsync();
```

支持 JSON、XML 和 FRX。文件缺失时生成内存草稿，首次保存前不会在磁盘上创建空文件。已有文件读取失败会返回错误。仅预览、打印或导出时请使用 `LoadAsync(path)`。Windows 设计器需要 WebView2 Runtime 和含 supportedOS 声明的 Avalonia 应用清单。

只注册设计人员有权查看的数据。所有启用源都要绑定到整表。预览上限为 32 张表、每表 1,000 行、合计 1 MiB。打开设计器之前可用 `ClearDesignerPreviewData()` 关闭自动快照，或用 `SetDesignerPreviewDataAsync` 指定脱敏样本。

## 本版更新

- Avalonia 的设计器使用进程内的本机静态资源服务，不再要求应用安装 ASP.NET Core 共享框架。Windows 上仍需 WebView2 Runtime。
- Web 和桌面设计器均已移除手动设置预览数据的按钮和弹窗。宿主传入数据和参数后，点击“预览”或按 F5 即可查看结果。
- WinForms 预览设置改进断打定位与导出选项的布局，窄窗口可以滚动查看纸张。已有模板无需转换。

## 从 preview.6 或更早版本升级

- 新增 `Report.LoadOrCreateAsync`。首次设计可直接注册数据，保存时防止同名草稿相互覆盖。
- 修复 Avalonia 设计器 WebView 初始化和关闭。宿主无需反射访问窗口。桌面设计器的消息参数不再依赖反射序列化。
- Windows x64 已验证 Native AOT 设计流程。Linux WebKitGTK 的 Native AOT 路径尚未验证。

## 从 preview.5 或更早版本升级

- 在「页面设置 → 纸张与边距」选择 A3、A4、A5、A6、ISO B4、ISO B5、Letter 或 Legal。方向和尺寸联动，保留自定义尺寸、边距和撤销。
- Avalonia 关闭设计器时，可选择保存并关闭、不保存或取消。按 Esc 或关闭确认窗口会返回编辑器。
- Windows 交互式桌面的报表打印支持 PDF 和 XPS 等虚拟队列。保存位置由驱动询问。后台应用请使用无需人工操作的队列。

## 从 preview.4 或更早版本升级

- 在导出或打印前检查无条件汇总直接引用的已声明列。缺列时提供表名、行号和列名。显式 null 和空表仍然合法。可用 report.SetRequiredFields("Items", "Name") 要求特定列，也可通过 report.BindingMode 使用 Strict 或 Compatible。请在升级前检查旧模板的缺列处理。
- JSON 注册增加 discoverFields 选项。使用 SetDesignerSampleAsync 提供获准展示的单表样本。自动表快照超限时可确认仅编辑版式。向导支持样例数据、选列、汇总和主从关系，SQL 试运行不再复用其他来源的结果。
- 逐联打印报告整批结果和中断点。默认桌面预览可确认打印目标。WPF 和 Avalonia 按需加载预览图，最多缓存三页。

## 按需接入

- 加载文件可以使用 `await Report.FromFileAsync(path)`。模板声明了 Items 数据源时，用 `report.RegisterJsonData("Items", json)` 绑定 JSON 数组。
- WPF、WinForms 和 Avalonia 项目可分别安装 `ArtsReport.Wpf`、`ArtsReport.WinForms` 和 `ArtsReport.Avalonia`。它们会引用设计器静态资源。WPF 和 WinForms 需要 Windows 和 WebView2 运行时。
- Web 应用可组合 `ArtsReport.Integration`、`ArtsReport.Viewer.Web` 和 `ArtsReport.Designer.Assets`。应用负责托管页面、资源与接口。
- 数据库连接及驱动由应用提供。需要数据库方言时可额外安装 `ArtsReport.Data.Providers`。
- `ArtsReport.NativeSdk` 需要另外部署匹配的 ArtsReportPrint 原生库。Native AOT 应用的动态脚本宿主目前只随包提供 win-x64 版本。

预览版的 API 和模板兼容性可能调整。请核对导入的 FRX 模板及输出效果。仅对可信模板开启 C# 脚本和数据库访问。

## Quick start

This preview removes the ASP.NET Core shared framework requirement from the Avalonia designer host, simplifies preview data settings and improves the WinForms preview layout. No template migration is required.

Use the .NET 8 console example above to create a PDF. For desktop integration choose the package matching your UI framework. Database drivers are supplied by the application. Enable C# scripting and database access only for trusted templates.

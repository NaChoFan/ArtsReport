<div align="center">
<h1>ArtsReport</h1>
<h3>全栈自研 .NET 8 报表引擎</h3>
<p><strong>全栈自研排版与导出 · 18 种专业业务组件 · 通吃桌面与 Web · C ABI 多语言集成</strong><br />不依赖浏览器进程与商业授权库，一套 WebAssembly 设计器覆盖 Avalonia / WPF / WinForms / ASP.NET Core，支持 30+ 种格式导出与原生 C ABI 调用。</p>
<p>
  <a href="https://www.nuget.org/packages/ArtsReport.Integration"><img src="https://img.shields.io/nuget/vpre/ArtsReport.Integration?style=flat-square&logo=nuget&label=NuGet" alt="NuGet" /></a>
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 8" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MITNC--1.0-10B981?style=flat-square" alt="MIT + NO CLAUDE (MITNC-1.0)" /></a>
</p>
<p>简体中文 · <a href="README.en.md">English</a></p>
<p><img src="docs/assets/designer-preview.png" alt="ArtsReport 报表设计器" width="900" /></p>
</div>

---

## 项目特点

- **全栈自研排版与导出引擎**：基于 `SkiaSharp` + `HarfBuzzSharp` 自主实现字体度量、自动换行、双遍渲染与复杂表格边框裁决；30+ 种导出格式全部自研，不依赖 Chromium / wkhtmltopdf 或商业/传染性开源库。
- **18 种专业业务组件**：覆盖票据、医疗、财务、制造与物流高频需求，从分格文本、交叉透视表到图表、仪表盘、矢量地图、PDF 签名域、RFID 标签及 40 种条码一应俱全。
- **一套设计器通吃桌面与 Web**：Avalonia、WPF、WinForms 与 ASP.NET Core 共用同一套 Blazor WebAssembly 设计器，内置支持自动补全与实时诊断的 C# 脚本编辑器和 `F5` 即时预览；Avalonia 端进程内托管，无需 ASP.NET Core 运行时。
- **C ABI 多语言集成**：通过 Native AOT 原生库（`ArtsReport.NativeSdk` / `ArtsReportPrint`）暴露标准 **C ABI**，C/C++、Go、Rust、Python、Delphi 等技术栈可直接通过 FFI 调用，无需部署 .NET 运行时。

---

## 整体架构

```mermaid
flowchart LR
    T["模板：JSON / XML / DOCX 导入"] --> E["全栈自研引擎：排版 · C# 脚本 · Skia"]
    D["多源数据：SQL / JSON / 对象 / CSV / REST"] --> E
    E --> O1["30+ 导出：PDF · XLSX · DOCX · ZPL"]
    E --> O2["打印与分发：桌面 · 逐联 · Email / Webhook"]
    W["统一 WASM 设计器：Avalonia · WPF · WinForms · Web"] <--> T
    N["C ABI 原生库：C/C++ · Go · Rust · Python · Delphi"] --> E
```

---

## 快速上手

### 10 行代码生成第一份 PDF（`.NET 8`）

```sh
dotnet add package ArtsReport.Integration --version 0.1.0-preview.10
```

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

### 在桌面应用中打开可视化设计器

在 UI 线程调用 `ArtsReport.Avalonia`、`ArtsReport.Wpf` 或 `ArtsReport.WinForms`：

```csharp
using var report = new ArtsReport.Avalonia.Report();
await report.LoadOrCreateAsync(path); // 支持 JSON / XML，文件不存在时自动新建内存草稿
report.RegisterData(dataSet, "Sales", enableAllTables: true);
await report.DesignAsync();
```

### 在 ASP.NET Core 中嵌入 Web 设计器

```csharp
using ArtsReport.AspNetCore.Designer;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddArtsReport();

var app = builder.Build();
app.MapArtsReport("/report/_artsreport");

app.MapGet("/designer/open", (HttpContext ctx, DesignerSessions sessions) =>
    sessions.Open(ctx, templateJson, previewData: null, async (_, updated, ct) =>
    {
        // 将设计器保存的模板持久化到业务存储
    }));

app.Run();
```

> 服务端会话托管内置会话令牌、同源校验、用户身份隔离、并发保存串行锁、`PathBase` 适配；省略保存回调时自动进入只读模式。

---

## 支持清单

| 类别 | 支持内容 |
| :--- | :--- |
| **模板与导入** | JSON（`.artsreport.json`）、XML、DOCX 反向导入（`DocxReportImporter`）、无文件起草（`LoadOrCreateAsync`）、版本化模板库协议 |
| **导出格式（30+）** | PDF（表单字段 / 数字签名 / 权限）、XLSX（冻结窗格）、DOCX、PPTX、ODS/ODT/ODP、RTF、HTML、SVG、PNG/JPEG/WebP/TIFF、ZPL、XPS/PS/DXF/HPGL 等 |
| **组件与条码** | 18 种组件（文本、分格文本、富文本、表格、交叉表、8 种图表、4 种仪表盘、Shapefile 地图、PDF 签名域、RFID 标签、邮编格、子报表等）· 40 种一维/二维条码 |
| **数据源与校验** | `DataSet`、SQL（含元数据代理）、JSON（`RegisterJsonData`）、对象图、CSV、XML、REST API、Greenplum、Google Sheets · `BindingMode.Strict` / `SetRequiredFields` 缺列拦截 |
| **打印与分发** | PDF/XPS 虚拟队列、逐联套打与中断点报告、分页按需预览 · 内置 Email / Webhook / FileSystem / OneDrive / Dropbox 投递通道 |

---

## NuGet 包结构

按应用形态按需引用：

| 分类 | NuGet 包 | 说明 |
| :--- | :--- | :--- |
| **核心入口** | `ArtsReport.Integration` | 聚合引擎包（排版、渲染、PDF/Excel/Word 导出、打印） |
| **桌面端** | `ArtsReport.Avalonia` | Avalonia 宿主（进程内托管设计器、预览与打印） |
| **桌面端** | `ArtsReport.Wpf` · `ArtsReport.WinForms` | Windows 桌面宿主（基于 WebView2） |
| **Web 端** | `ArtsReport.AspNetCore` | ASP.NET Core 中间件与安全会话托管 |
| **Web 端** | `ArtsReport.Viewer.Web` · `ArtsReport.Designer.Assets` | Web 预览组件与全端共用的 WebAssembly 设计器静态资源 |
| **原生与扩展** | `ArtsReport.NativeSdk` · `ArtsReport.Data.Providers` | C ABI 多语言原生 SDK（配合 `ArtsReportPrint` 原生库）/ 数据库方言支持 |

---

<details>
<summary><strong>运行环境、安全边界与预览版说明</strong></summary>

- **桌面运行环境**：Windows 桌面设计器需要 **WebView2 Runtime**（Avalonia 应用清单需包含 `supportedOS` 声明）；Avalonia 进程内托管设计器静态资源，不依赖 ASP.NET Core 运行时。
- **预览数据限制**：自动表快照上限为 **32 张表、每表 1,000 行、合计 1 MiB**。请仅注册授权可见数据，或使用 `SetDesignerPreviewDataAsync` / `SetDesignerSampleAsync` 传入脱敏样本，也可用 `ClearDesignerPreviewData()` 关闭自动快照。
- **可信模板边界**：仅对可信模板启用 C# 脚本和数据库访问；数据库连接与驱动由宿主应用自行提供。
- **Native AOT**：Windows x64（`win-x64`）设计流程已验证；Linux WebKitGTK 的 Native AOT 路径尚未验证。
- **预览版提示**：`0.1.0-preview.*` 期间 API 与模板兼容性可能继续调整。

</details>

---

## 致谢

ArtsReport 的实现离不开以下优秀的开源项目与社区（排名不分先后）：

- [SkiaSharp](https://github.com/mono/SkiaSharp) & [HarfBuzzSharp](https://github.com/mono/SkiaSharp)（底层基于 [Skia](https://skia.org/) 与 [HarfBuzz](https://harfbuzz.github.io/)）—— 跨平台 2D 图形渲染、文本整形与字体度量
- [Roslyn (`Microsoft.CodeAnalysis`)](https://github.com/dotnet/roslyn) —— 报表 C# 脚本编译执行与设计器智能补全、实时诊断服务
- [ASP.NET Core & Blazor](https://github.com/dotnet/aspnetcore) —— WebAssembly 可视化设计器运行时与 Web 会话托管
- [Avalonia UI](https://github.com/AvaloniaUI/Avalonia) —— 跨平台桌面宿主界面框架
- [CodeMirror 6](https://github.com/codemirror/dev) —— 设计器内置 C# 脚本代码编辑器
- [bwip-js](https://github.com/metafloor/bwip-js) —— 设计器端扩展一维/二维条码位图编码

---

## 许可证

本项目采用 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE) 许可公开源码。第 2 条对 Anthropic 等特定主体作出限制。使用、修改或分发时请遵守完整许可条款。第三方代码与示例保留各自的许可证。

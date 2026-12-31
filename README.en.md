<div align="center">
<h1>ArtsReport</h1>
<h3>Full-stack .NET 8 reporting engine</h3>
<p><strong>Custom Layout &amp; Export Engine · 18 Business Components · Desktop &amp; Web · C ABI Polyglot SDK</strong><br />Zero headless browsers or commercial library lock-in. One WebAssembly visual designer for Avalonia, WPF, WinForms &amp; ASP.NET Core, 30+ export formats, and Native AOT C ABI integration.</p>
<p>
  <a href="https://www.nuget.org/packages/ArtsReport.Integration"><img src="https://img.shields.io/nuget/vpre/ArtsReport.Integration?style=flat-square&logo=nuget&label=NuGet" alt="NuGet" /></a>
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 8" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MITNC--1.0-10B981?style=flat-square" alt="MIT + NO CLAUDE (MITNC-1.0)" /></a>
</p>
<p><a href="README.md">简体中文</a> · English</p>
<p><img src="docs/assets/designer-preview.png" alt="ArtsReport Visual Designer" width="900" /></p>
</div>

---

## Highlights

- **Full-Stack Custom Layout & Export Engine**: Built directly on `SkiaSharp` + `HarfBuzzSharp` with custom font metrics, line breaking, `DoublePass` pagination, and table border resolution. All 30+ export formats are implemented in-house — zero Chromium/wkhtmltopdf processes and zero commercial or copyleft dependencies.
- **18 Professional Business Components**: Built for real-world invoices, healthcare forms, manufacturing, and logistics — from cellular text and pivot matrices to charts, gauges, vector maps, PDF signature fields, RFID labels, and 40 barcode symbologies.
- **One Designer for Desktop & Web**: Avalonia, WPF, WinForms, and ASP.NET Core share the same Blazor WebAssembly visual designer with `F5` live preview and a C# script editor featuring autocomplete and live diagnostics. Avalonia hosts designer assets in-process with no ASP.NET Core runtime required.
- **C ABI Polyglot Integration**: Native AOT library (`ArtsReport.NativeSdk` / `ArtsReportPrint`) exposing a standard **C ABI**, allowing C/C++, Go, Rust, Python, and Delphi apps to call rendering and printing via FFI without shipping a .NET runtime.

---

## How It Fits Together

```mermaid
flowchart LR
    T["Templates: JSON / XML / DOCX Import"] --> E["Custom Engine: Layout · C# Scripting · Skia"]
    D["Data Sources: SQL / JSON / Object / CSV / REST"] --> E
    E --> O1["30+ Exports: PDF · XLSX · DOCX · ZPL"]
    E --> O2["Print & Delivery: Desktop · Continuous · Email / Webhook"]
    W["Unified WASM Designer: Avalonia · WPF · WinForms · Web"] <--> T
    N["C ABI Native SDK: C/C++ · Go · Rust · Python · Delphi"] --> E
```

---

## Quick Start

### Generate a PDF in 10 Lines (`.NET 8`)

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

### Launch the Visual Designer in Desktop Apps

Works with `ArtsReport.Avalonia`, `ArtsReport.Wpf`, or `ArtsReport.WinForms` on the UI thread:

```csharp
using var report = new ArtsReport.Avalonia.Report();
await report.LoadOrCreateAsync(path); // JSON or XML — creates an in-memory draft if missing
report.RegisterData(dataSet, "Sales", enableAllTables: true);
await report.DesignAsync();
```

### Embed the Designer in ASP.NET Core

```csharp
using ArtsReport.AspNetCore.Designer;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddArtsReport();

var app = builder.Build();
app.MapArtsReport("/report/_artsreport");

app.MapGet("/designer/open", (HttpContext ctx, DesignerSessions sessions) =>
    sessions.Open(ctx, templateJson, previewData: null, async (_, updated, ct) =>
    {
        // Save updated template to your store
    }));

app.Run();
```

> Session hosting includes per-session tokens, same-origin enforcement, user identity isolation, serialized save locking, `PathBase` support, and automatic read-only mode when no save callback is provided.

---

## Capability Matrix

| Category | Supported |
| :--- | :--- |
| **Templates & Import** | JSON (`.artsreport.json`), XML, DOCX-to-template import (`DocxReportImporter`), in-memory drafting (`LoadOrCreateAsync`), versioned template library protocol |
| **Export Formats (30+)** | PDF (form fields / digital signatures / permissions), XLSX (freeze panes), DOCX, PPTX, ODS/ODT/ODP, RTF, HTML, SVG, PNG/JPEG/WebP/TIFF, ZPL, XPS/PS/DXF/HPGL, etc. |
| **Components & Barcodes** | 18 components (text, cellular text, rich text, table, matrix, 8 chart types, 4 gauge styles, Shapefile map, PDF signature field, RFID label, zip code, subreport, etc.) · 40 1D/2D barcodes |
| **Data & Validation** | `DataSet`, SQL (with metadata proxy), JSON (`RegisterJsonData`), object graphs, CSV, XML, REST API, Greenplum, Google Sheets · `BindingMode.Strict` / `SetRequiredFields` checks |
| **Printing & Delivery** | PDF/XPS virtual queues, continuous/multi-part batch printing with breakpoint reporting, on-demand preview paging · Email / Webhook / FileSystem / OneDrive / Dropbox transports |

---

## Modular Packages

Install only the layer your app needs:

| Category | Package | Description |
| :--- | :--- | :--- |
| **Core** | `ArtsReport.Integration` | All-in-one engine package (layout, rendering, PDF/Excel/Word export, printing) |
| **Desktop** | `ArtsReport.Avalonia` | Avalonia host with in-process designer, preview, and printing |
| **Desktop** | `ArtsReport.Wpf` · `ArtsReport.WinForms` | Windows desktop hosts powered by WebView2 |
| **Web** | `ArtsReport.AspNetCore` | ASP.NET Core middleware & secure designer session hosting |
| **Web** | `ArtsReport.Viewer.Web` · `ArtsReport.Designer.Assets` | Web viewer and shared Blazor WebAssembly designer assets |
| **Native & Ext** | `ArtsReport.NativeSdk` · `ArtsReport.Data.Providers` | C ABI polyglot native SDK (paired with `ArtsReportPrint`) and database dialects |

---

<details>
<summary><strong>Runtime Requirements, Security &amp; Preview Notes</strong></summary>

- **Desktop prerequisites**: Windows desktop designers require the **WebView2 Runtime** (Avalonia apps also need a `supportedOS` manifest entry). Avalonia hosts designer assets in-process with no ASP.NET Core runtime dependency.
- **Preview data boundaries**: Automatic designer snapshots are capped at **32 tables**, **1,000 rows/table**, and **1 MiB** total. Use `SetDesignerPreviewDataAsync` / `SetDesignerSampleAsync` for sanitized samples or `ClearDesignerPreviewData()` to disable auto-snapshots.
- **Trusted templates**: Enable C# scripting and database access only for trusted templates. Database drivers and connections are supplied by the host application.
- **Native AOT**: Designer workflows are verified on **Windows x64** (`win-x64`); Linux WebKitGTK Native AOT is not yet verified.
- **Preview status**: `0.1.0-preview.*` APIs and template compatibility may still evolve.

</details>

---

## Acknowledgments

ArtsReport is built on top of these great open-source projects (in no particular order):

- [SkiaSharp](https://github.com/mono/SkiaSharp) & [HarfBuzzSharp](https://github.com/mono/SkiaSharp) (powered by [Skia](https://skia.org/) and [HarfBuzz](https://harfbuzz.github.io/)) — cross-platform 2D rendering, text shaping, and font metrics
- [Roslyn (`Microsoft.CodeAnalysis`)](https://github.com/dotnet/roslyn) — C# report scripting, autocomplete, and live compiler diagnostics
- [ASP.NET Core & Blazor](https://github.com/dotnet/aspnetcore) — WebAssembly visual designer runtime and secure web session hosting
- [Avalonia UI](https://github.com/AvaloniaUI/Avalonia) — cross-platform desktop host UI framework
- [CodeMirror 6](https://github.com/codemirror/dev) — embedded C# script editor in the visual designer
- [bwip-js](https://github.com/metafloor/bwip-js) — extended 1D/2D barcode rendering in the designer

---

## License

ArtsReport is source-available under the [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE). Section 2 excludes Anthropic and other specified parties. See the full license for the terms of use, modification and redistribution. Third-party code and samples retain their own licenses.

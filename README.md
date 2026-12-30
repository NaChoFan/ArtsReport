# ArtsReport · 艺报表

[多语言 C ABI 示例](demo/Native/README.md) · [C++ 与 Rust 进程内模态示例](docs/native-runtime.md)

[简体中文](#快速开始) · [English](#english) · [NuGet 0.1.0-preview.10](https://www.nuget.org/packages/ArtsReport.Integration/0.1.0-preview.10) · [C# QuickStart](demo/QuickStart/Program.cs)

艺报表是面向 .NET 的报表引擎。用同一套 WebAssembly 设计器在浏览器和桌面端制作模板，再由应用绑定数据、分组汇总、分页预览，生成销售清单、仓储单据或条码标签。

ArtsReport is a .NET reporting engine with a WebAssembly designer shared by web and desktop apps. Design a template once, then bind data in your application to produce paginated sales reports, warehouse documents or barcode labels.

## 快速开始

安装 [global.json](global.json) 指定的 .NET SDK 9.0.315 和 .NET 8 运行时，在仓库根目录执行以下命令。首次还原需要访问 NuGet.org，无需先编译引擎。

```sh
dotnet run --project demo/QuickStart
```

打开终端显示的 `output/sales-<guid>.pdf`。两行商品应合计 **5 件、42.00 元**。每次运行都会生成新文件，无需数据库或打印机。

按项目类型查阅[控制台与桌面接入](docs/quick-start-integration.md)或 [Web 嵌入示例](demo/Web/README.md)。ASP.NET Core 应用只需引用 [ArtsReport.AspNetCore](src/ArtsReport.AspNetCore/NUGET.md)，注册服务并挂载设计器，MVC 和 Minimal API 共用同一个报表入口。在 [Avalonia Demo](demo/README.md#试用纸张设置和关闭确认) 中可以试用 A3、A4 快捷设置和新版关闭确认框。

升级已有应用时，请核对[字段校验与设计样本](docs/dataset-registration.md)和 [24 个预览包的下载链接与 SHA-256](docs/releases/0.1.0-preview.10.json)。

![快速入门生成的销售清单，2 本笔记本和 3 支签字笔，共 42.00 元。QuickStart PDF showing five items totaling CNY 42.00.](docs/assets/quickstart.png)

### 在自己的项目中生成 PDF

在 .NET 8 控制台项目中安装预览包，把[销售清单模板](demo/QuickStart/hello.artsreport.json)放到项目目录。在该目录运行以下示例。

```sh
dotnet add package ArtsReport.Integration --version 0.1.0-preview.10
```

```csharp
using ArtsReport.Integration;
using ArtsReport.Rendering;

using var report = await Report.FromFileAsync("hello.artsreport.json");
report.RegisterJsonData("Items", """
    [
      { "Name": "精装笔记本", "Quantity": 2, "Amount": 30.00 },
      { "Name": "中性签字笔", "Quantity": 3, "Amount": 12.00 }
    ]
    """);
report.SetParameter("Caption", "销售清单 · 快速入门");
var pdf = await report.RenderAsync(RenderFormat.Pdf);
await File.WriteAllBytesAsync("sales.pdf", pdf.Content);
```

`Items` 对应模板的数据源，`Amount` 是每行总金额。试着添加一行商品，模板会重新计算合计。要生成 Excel 工作簿，把格式换成 `RenderFormat.Xlsx`，文件名改为 `sales.xlsx`。部署时可照[完整示例](demo/QuickStart/README.md)将模板复制到应用输出目录。

### 选择使用场景

| 应用或场景 | 从仓库根目录运行 | 示例源码 |
| --- | --- | --- |
| Web | `dotnet run --project demo/Web` | [ASP.NET Core 接口](demo/Web/Program.cs) · [浏览器调用](demo/Web/wwwroot/app.js) |
| WinForms 传入 DataSet | `dotnet run --project demo/WinForms` | [构造数据集](demo/WinForms/Data/SalesData.cs) · [按钮中绑定](demo/WinForms/Views/DemoForm.cs) |
| 报表维护 SQL，设计和打印传参（WinForms） | `dotnet run --project demo/SqlParameters` | [打印按钮](demo/SqlParameters/Views/DemoForm.cs) · [SQL 参数映射](demo/SqlParameters/orders.artsreport.json) · [测试 SQLite 连接](demo/README.md#在设计器测试-sqlite-连接) |
| WPF | `dotnet run --project demo/Wpf` | [预览、设计与打印](demo/Wpf/Views/MainWindow.xaml.cs) |
| Avalonia | `dotnet run --project demo/Avalonia` | [加载和编辑本地模板](demo/Avalonia/Views/MainWindow.axaml.cs) |
| 按单号查询 SQLite 数据 | `dotnet run --project samples/Warehouse` | [采购入库与销售出库](samples/Warehouse/README.md) |
| 生成 Excel 工作簿 | `dotnet run --project samples/Examples -- sales.xlsx` | [导出示例](samples/Examples/README.md) |

打开 [Web 示例](http://127.0.0.1:5188)，点击 **预览** 查看报表。**打印** 会打开浏览器打印对话框，**静默打印** 会直接向 Web 服务所在电脑的默认打印机提交任务。

WPF、WinForms 和仓储示例需要 Windows。Windows 桌面设计器需要 WebView2。[桌面示例](demo/README.md)使用 `LoadOrCreateAsync(path)` 和 `DesignAsync()` 新建或编辑模板，首次保存时才创建文件。预览已有模板用 `LoadAsync(path)` 和 `ShowAsync()`。详见[单据设计示例](docs/desktop-dll-integration.md#指定文件名设计单据)。

### 功能与接入

- **模板和排版** 支持 JSON、XML 和 FastReport FRX。可用主从数据带、分组、交叉表、图表、条码和子报表组织内容。[输出格式](src/ArtsReport.Rendering/Contracts/RenderFormat.cs)包括 HTML、PDF、XLSX、DOCX、SVG、PNG 等 31 种。
- **数据和脚本** 可直接绑定 JSON、对象集合或 DataSet。使用 NuGet 预览包执行 SQL 时，由应用提供驱动，通过 `CreateDbConnection` 为允许的数据源创建连接。仅为审核过的模板开启 C# 脚本，脚本拥有运行账户的权限。
- **原生应用** 托管应用发布为 `win-x64` Native AOT 后，如需动态 C#，请保留完整的 `ScriptHost/` 目录。其他语言可从 [C++ 和 Rust 控制台示例](demo/Native/README.md)、[C++ 桌面示例](demo/Cpp/README.md)、[C ABI](docs/native-c-abi.md) 和[多语言 SDK](sdk/README.md)接入。

### 由应用提供数据

`ArtsReport.Integration` 不安装数据库驱动。应用已查好数据时，直接使用 `report.RegisterJsonData("Orders", json)` 绑定行集即可。

需要执行可信模板中的 SQL 时，由应用引用自己使用的数据库驱动，并为允许的数据源提供新连接。例如应用已有 SQL Server 驱动和名为 `ordersConnectionString` 的配置值时，可以在准备报表前设置以下回调。

```csharp
report.CreateDbConnection = (source, _) => source.Name == "Orders"
    ? new Microsoft.Data.SqlClient.SqlConnection(ordersConnectionString)
    : throw new InvalidOperationException("未授权的数据源。");
```

每次返回一个新的未打开连接，报表负责打开和释放。回调优先于模板连接，不需要打开 `EnableDatabaseConnections`，也不会给设计器授予访问数据库的权限。

需要设计器测试连接、列出表和预览查询时，应用可额外引用 `ArtsReport.Data.Providers`。它只提供 SQL 方言，实际连接仍由应用创建。下面的示例将设计器访问限定到应用配置的一条连接。

```csharp
report.DatabaseProviders.Register(
    new ArtsReport.Data.Providers.SqlServerProviderFactory(
        _ => new Microsoft.Data.SqlClient.SqlConnection(ordersConnectionString)));
```

从旧版本升级时，普通 .NET 和 Native AOT 的注册表现在都默认为空。如果原来依赖模板连接，需显式注册所需方言并仅对可信模板设置 `report.EnableDatabaseConnections = true`。无参方言工厂通过宿主预先配置的 `DbProviderFactories` 创建连接。

### 兼容性与上线前检查

| 范围 | 已知限制与建议 |
| --- | --- |
| FRX 迁移 | 本仓库测试的 109 份样例中，105 份通过严格加载，其中 1 份需先展开父模板。另 4 份涉及外部地图、嵌套业务对象或自定义求和，需显式转换。 |
| 版式与分页 | 633 页浏览器打印对照中仍有字体、换行和图表差异。超大报表只对照了前 3 页。上线前请用实际数据检查长表分页与合计。 |
| PDF 与 Excel | 独立浏览器设计器导出的 PDF 正文为 96 DPI 位图，无法搜索或复制文字。需要可搜索正文时请用 .NET 导出。XLSX 原生单元格无法完整保留字符高亮和四边独立的毫米留白。 |
| 系统打印 | [桌面示例](demo/README.md)通过包内的打印服务提交报表布局。Windows 使用系统队列，Linux 和 macOS 使用 CUPS。请在目标设备核对纸张、边距、份数和条码。 |

### 从源码运行

本仓库包含引擎、设计器和多语言 SDK。工程名、程序集和命名空间统一使用 `ArtsReport.*`。六个托管 Demo 从 NuGet.org 还原 `0.1.0-preview.10`，修改引擎源码后需单独验证源码构建。WinForms、WPF 和 Avalonia 支持[从数据集拖放字段和 F5 预览](demo/README.md#从数据集拖字段到模板)，也可以[从预览窗口打印](demo/README.md#从预览窗口打印)。

在 Windows 上构建本仓库、运行测试并启动独立设计器。

```sh
dotnet build ArtsReport.slnx -v:minimal -m:1
dotnet test ArtsReport.slnx --no-build -m:1
dotnet run --project src/ArtsReport.Designer.WebAssembly
```

打开终端显示的本地地址，载入[带内嵌数据的示例](samples/fastreport/data-band-fields.frx)，按 **F5** 查看预览。要验证宿主数据，可通过 `artsReportHost.openWithPreviewData` 传入[区域销售明细](samples/templates/regional-sales.frx)的内容、文件名和[九笔订单](samples/data/regional-sales.preview.json)的 JSON 文本。按 **F5**，只选“华南”，应看到 **3 行、486 元**。

在 PowerShell 7 中运行 [./scripts/pack-nuget.ps1](scripts/pack-nuget.ps1) 可生成本地 NuGet 包。示例项目继续使用各自项目文件声明的预览版。

[接入指南](docs/integration-guide.md) · [最小示例](demo/README.md) · [进阶示例](samples/README.md) · [多语言 SDK](sdk/README.md)

---

## English

[简体中文](#快速开始) · [NuGet package](https://www.nuget.org/packages/ArtsReport.Integration/0.1.0-preview.10) · [Sample PDF preview](docs/assets/quickstart.png)

### Quick start

Install .NET SDK 9.0.315 as specified in [global.json](global.json) and the .NET 8 runtime. Run this command from the repository root. The first restore needs access to NuGet.org. You can run the sample without building the engine.

```sh
dotnet run --project demo/QuickStart
```

Open the path printed in your terminal. Each run creates a new `output/sales-<guid>.pdf` with two product lines totaling **5 items and CNY 42.00**. No database or printer is required.

### Generate a PDF in your own application

In a .NET 8 console project, install the preview package and copy the [sales template](demo/QuickStart/hello.artsreport.json) into the project directory. Run this example from that directory.

```sh
dotnet add package ArtsReport.Integration --version 0.1.0-preview.10
```

```csharp
using ArtsReport.Integration;
using ArtsReport.Rendering;

using var report = await Report.FromFileAsync("hello.artsreport.json");
report.RegisterJsonData("Items", """
    [
      { "Name": "Notebook", "Quantity": 2, "Amount": 30.00 },
      { "Name": "Gel pen", "Quantity": 3, "Amount": 12.00 }
    ]
    """);
report.SetParameter("Caption", "Sales report");
var pdf = await report.RenderAsync(RenderFormat.Pdf);
await File.WriteAllBytesAsync("sales.pdf", pdf.Content);
```

`Items` names the data source in the template. Each `Amount` is a line total. Add a row to see the totals update. The column headings and total label are in Chinese. Edit them in the template to translate them. For an Excel workbook, use `RenderFormat.Xlsx` and change the filename to `sales.xlsx`. The [sample project](demo/QuickStart/Demo.QuickStart.csproj) shows how to copy the template to the output directory.

### Choose a sample

| App or task | Run from the repository root | Source |
| --- | --- | --- |
| Web | `dotnet run --project demo/Web` | [ASP.NET Core endpoints](demo/Web/Program.cs) · [Browser code](demo/Web/wwwroot/app.js) |
| WinForms with a DataSet | `dotnet run --project demo/WinForms` | [Create the dataset](demo/WinForms/Data/SalesData.cs) · [Bind it in the handlers](demo/WinForms/Views/DemoForm.cs) |
| Pass parameters to template SQL at design and print time (WinForms) | `dotnet run --project demo/SqlParameters` | [Print handler](demo/SqlParameters/Views/DemoForm.cs) · [SQL parameter mapping](demo/SqlParameters/orders.artsreport.json) · [SQLite database](demo/SqlParameters/sales.db) |
| WPF | `dotnet run --project demo/Wpf` | [Preview, design and print](demo/Wpf/Views/MainWindow.xaml.cs) |
| Avalonia | `dotnet run --project demo/Avalonia` | [Load and edit local templates](demo/Avalonia/Views/MainWindow.axaml.cs) |
| Query SQLite by document number | `dotnet run --project samples/Warehouse` | [Stock receipts and shipments](samples/Warehouse/README.md) |
| Create an Excel workbook | `dotnet run --project samples/Examples -- sales.xlsx` | [Export samples](samples/Examples/README.md) |

Open the [web sample](http://127.0.0.1:5188) and select **预览** (Preview). **打印** (Print) opens the browser print dialog. **静默打印** (Silent print) sends a job directly to the default printer on the machine running the web app.

WPF, WinForms and the warehouse sample require Windows. The desktop designer on Windows requires WebView2. The [desktop samples](demo/README.md) use `LoadOrCreateAsync(path)` and `DesignAsync()` to create or edit a template. New files are created on first save. Use `LoadAsync(path)` and `ShowAsync()` to preview an existing file.

### Features and integration

- **Templates and layout.** Work with JSON, XML and FastReport FRX templates. Combine master-detail bands, groups, cross-tabs, charts, barcodes and subreports. The engine defines [31 output formats](src/ArtsReport.Rendering/Contracts/RenderFormat.cs), including HTML, PDF, XLSX, DOCX, SVG and PNG.
- **Data and scripting.** Bind JSON, object collections or a DataSet. For SQL with the NuGet preview, supply the database driver and use `CreateDbConnection` to create connections for approved sources. Enable C# scripts only for reviewed templates. They run with the permissions of the application account.
- **Native applications.** For dynamic C# in a `win-x64` Native AOT application, deploy the entire `ScriptHost/` directory. For other languages, see the [C++ and Rust console samples](demo/Native/README.md), [C++ desktop sample](demo/Cpp/README.md), [C ABI](docs/native-c-abi.md) and [SDKs](sdk/README.md).

### Compatibility and production checks

| Area | Limits and checks |
| --- | --- |
| FRX migration | Of 109 samples tested in this repository, 105 passed strict loading, including one that required expanding a parent template. Four needed explicit conversion for external maps, nested business objects or a custom sum. |
| Layout and pagination | The 633-page browser print comparison showed differences in fonts, line breaks and charts. Only the first three pages of the largest report were compared. Check pagination and totals with production-sized data. |
| PDF and Excel | The standalone browser designer renders PDF body text as 96 DPI images. Use the .NET exporter for searchable text. Native XLSX cells cannot fully preserve character highlighting or independent padding on each side in millimeters. |
| System printing | The desktop samples print report layouts through Windows queues or CUPS on Linux and macOS. Verify paper size, margins, copies, barcode readability and recovery after going offline on the target printer. |

### Build from source

This repository contains the engine, designer and SDKs. Project names, assemblies and namespaces use `ArtsReport.*`. The six managed demos use version `0.1.0-preview.10` from NuGet.org. Run the source build separately to test local changes. The WinForms, WPF and Avalonia demos support field drag-and-drop, F5 preview of registered data and printing from the preview window.

On Windows, build the solution, run the tests and start the standalone designer.

```sh
dotnet build ArtsReport.slnx -v:minimal -m:1
dotnet test ArtsReport.slnx --no-build -m:1
dotnet run --project src/ArtsReport.Designer.WebAssembly
```

Open the local URL printed in your terminal. Load the [sample with inline data](samples/fastreport/data-band-fields.frx) and press **F5**. To test host data, call `artsReportHost.openWithPreviewData` with the [regional sales template](samples/templates/regional-sales.frx) content, its file name and the [nine sample orders](samples/data/regional-sales.preview.json) as JSON text. Press **F5**. Select only **华南** (South China). You should see **3 rows totaling CNY 486**.

Further reading in Chinese · [Integration](docs/integration-guide.md) · [Desktop and web samples](demo/README.md) · [Advanced examples](samples/README.md) · [SDKs](sdk/README.md)

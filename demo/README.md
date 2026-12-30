# ArtsReport 最小集成示例

[多语言 C ABI 简例](Native/README.md) · [C++ 与 Rust 的 NuGet 还原、双运行时和脚本选装](../docs/native-runtime.md)

打开 [ArtsReport.Demos.slnx](ArtsReport.Demos.slnx)，将要体验的项目设为启动项目。也可以在本目录执行 `dotnet run --project WinForms`。六个托管项目统一引用 NuGet.org 上的 `ArtsReport.*` 版本 `0.1.0-preview.10`，可以单独复制项目目录运行。

## 打开或新建报表

在 [WinForms](WinForms/Views/DemoForm.cs)、[WPF](Wpf/Views/MainWindow.xaml.cs) 或 [Avalonia](Avalonia/Views/MainWindow.axaml.cs) 示例中，把路径末尾的文件名改为尚不存在的 `sales.frx`，再点「设计」。新模板自带页眉、明细和页脚。展开「数据」里的 `Items`，将 `Name` 拖到明细带，按 F5 查看商品。

第一次保存时才会创建文件。放弃设计不会留下空模板。也可以直接选择已有的 JSON、XML 或 FRX 模板编辑，保存后点「预览」查看结果。预览和打印都要求文件已经存在。

## 试用纸张设置和关闭确认

在 [Avalonia 示例](Avalonia/Views/MainWindow.axaml.cs)点「设计」，打开「页面设置 → 纸张与边距」。随附的销售清单是自定义尺寸，选择 A3 后宽高会变为 297 × 420 毫米，切到横向后为 420 × 297 毫米。切换纸张会保留页边距和组件位置。也可以直接输入宽高，或按 Ctrl+Z 撤销上一步。

关闭有修改的设计器时，选择「不保存」可保留原模板。按 Esc 或关闭确认框会继续编辑。「保存并关闭」会把设计写回当前文件，保存成功后才退出。

## WinForms

在 Visual Studio 中右键 [DemoForm.cs](WinForms/Views/DemoForm.cs)，选择“查看设计器”，双击按钮即可进入对应的 `Click` 事件。运行后可以直接用随附模板，也可以选择自己的 JSON、XML 或 FRX 文件。

| 按钮 | 事件 | 关键调用 |
| --- | --- | --- |
| 选择文件 | `SelectFileButton_Click` | `OpenFileDialog` 选取报表路径 |
| 设计 | `DesignButton_Click` | `await report.DesignAsync()` |
| 预览 | `PreviewButton_Click` | `await report.ShowAsync()` |
| 打印 | `PrintButton_Click` | 确认 `PrintDialog` 后调用 `report.PrintAsync(options)` |
| 静默打印 | `SilentPrintButton_Click` | `await report.PrintAsync(options)` 可在代码中指定队列 |

设计用 `LoadOrCreateAsync`，预览和两种打印用 `LoadAsync`。损坏或无法读取的文件会报告错误。

## 从数据集拖字段到模板

WinForms、WPF 和 Avalonia 都随程序提供 [blank.artsreport.json](WinForms/blank.artsreport.json)。这份模板只有一个空的明细带，没有预先定义表和字段。

1. 在示例窗口点“选择文件”，选程序目录下的 `blank.artsreport.json`，再点“设计”。
2. 在左侧点“数据”，展开 `Items`。将 `Name` 和 `UnitPrice` 分别拖到 `Details` 带的不同位置。首个字段会将未绑定的明细带绑定到 `Items`。
3. 按 F5 查看两行商品及单价 15.00 和 4.00。保存会写回当前文件，若要保留空白模板，可以先选它的副本。

选中明细带后也可以依次单击字段，让设计器在可用位置自动排列。需要自己确定落点时，继续使用拖放。如果自动快照超限，可在提示中选择仅编辑字段和版式。需要完整核对合计时，重新打开符合限制的数据集或使用获准的样本。

在自己的程序中，使用对应桌面包的 `Report`。在 UI 线程上指定模板路径 `templatePath`，传入允许设计人员查看的 `DataSet`。让数据集保持可用，直到设计窗口关闭。

```csharp
using var report = new Report();
await report.LoadOrCreateAsync(templatePath);
report.RegisterData(data, "Sales", enableAllTables: true);
await report.DesignAsync();
```

`enableAllTables: true` 启用本次注册的表，只有列、没有行时也能拖放。所有启用源均已绑定到整张表时，F5 直接显示打开设计器时的[数据集快照](../docs/dataset-registration.md)。模板保存字段定义与表达式，不保存商品行。请只注册允许设计人员查看的数据。

这三个示例始终注册销售表。选取其他模板时，引用名为 `Sales.Items` 或尚未指定引用名的同名 `Items` 源可能会使用示例行。要用数据库查询预览订单，请运行 [SqlParameters](SqlParameters)。

## 业务系统传数据集

在 [WinForms](WinForms/Views/DemoForm.cs)、[WPF](Wpf/Views/MainWindow.xaml.cs) 和 [Avalonia](Avalonia/Views/MainWindow.axaml.cs) 的按钮事件里，加载模板后、调用预览或打印前绑定数据集。

```csharp
await report.LoadAsync(filePath.Text);
using var data = SalesData.Create();  // 换成业务系统返回的 DataSet
report.RegisterData(data, "Sales");
await report.ShowAsync();             // 打印按钮在相同位置调用打印接口
```

[SalesData.Create()](WinForms/Data/SalesData.cs) 返回的 `Items` 表有 `Name`、`Quantity`、`Amount` 和 `UnitPrice` 四列。[销售清单](WinForms/hello.artsreport.json) 原有前三列，设计时自动补上可拖放的单价列。点预览应看到两行，合计 5 件、42.00 元。模板通过 `Sales.Items` 找到表，保存时不包含商品行。

[Web](Web/Program.cs) 和 [QuickStart](QuickStart/Program.cs) 用 `RegisterJsonData("Items", itemsJson)` 绑定同样的明细。[C++](Cpp/main.cpp) 用 `RegisterData(items)` 传入 JSON 数组，再用 `DesignWithPreviewData()` 明确允许随附模板在设计器中查看样本。

## 从预览窗口打印

WinForms、WPF 和 Avalonia 都可以直接在预览窗口中选机并确认份数。确认前请核对显示的内容和打印范围。更换模板或刷新导致旧预览失效时，请在新预览中重新核对。多联作业中途失败时，先根据回执核对已提交的联次和队列状态，避免整单重复打印。

## WinForms 和 Avalonia 队列打印

打开“设计 → 报表设置 → 基本信息”，填写打印电脑上的完整队列名并保存。留空使用系统默认打印机。普通打印允许在对话框中改选。静默打印时，可以在代码中为本次作业指定其他打印机。下面的调用会实际提交一份。

```csharp
using ArtsReport.Printing.Core;
using Demo.WinForms.Data;
using Report = ArtsReport.WinForms.Report;

using var report = new Report();
await report.LoadAsync("hello.artsreport.json");
using var data = SalesData.Create();
report.RegisterData(data, "Sales");
// 可选。覆盖本实例的模板默认值，未保存模板时不会写回磁盘。
report.DefaultPrinterName = "收费窗口一";
// 本次作业只发往指定设备，不改变报表或系统默认值。
var result = await report.PrintAsync(new PrintOptions { PrinterName = "收费窗口二" });
```

改为 `await report.PrintAsync()` 会先取报表默认队列，再取系统默认队列。已准备页面使用准备时的设置，需要临时覆盖时向 `PrintPreparedAsync` 传入同样的选项。指定的队列不存在会报错，不能自动切换。打印成功只表示提交完成。

## 用模拟数据集或 SQL 查询结果设计报表

在 Windows 的 `demo` 目录运行 `dotnet run --project SqlParameters`，使用随附的[订单模板](SqlParameters/orders.artsreport.json)。选订单 `1002`，把最少数量设为 `3`。切换“设计数据”，点“设计”，在设计器里按 F5。

| 设计数据 | 本次如何取数 | 预览内容 |
| --- | --- | --- |
| 按参数执行 SQL（默认） | 对只读的 `sales.db` 执行每个启用源的模板查询，每表最多取 200 行 | 便签纸，4 件，24.00 元 |
| 注入模拟数据集 | 直接使用 [SampleOrders](SqlParameters/Data/SampleOrders.cs) 提供的 `DataSet`，不连接数据库 | 模拟 · 便携印章，4 件，99.60 元 |

接入自己的模拟数据集时，按模板内部数据源名给表命名，例如 `Items`。每个启用源都要有对应的表，无记录时保留列并传入空表。在[设计按钮](SqlParameters/Views/DemoForm.cs)中，加载模板并设置参数后，可以这样传数据。

```csharp
using var data = SampleOrders.Create(1002, 3);
string preview = OrderDesignData.FromDataSet(report, data);
await report.SetDesignerPreviewDataAsync(preview);
await report.DesignAsync();
```

两种方式都会把缺少的列补进字段列表，已有列的显示名和类型保持不变。空白模板还可以直接从模拟表建立数据字典。保存时会保留字段定义，模拟行和本次参数值不会写入模板。F5 使用打开时的数据，修改 SQL 后请保存并重新打开设计器。窗体的“预览”和两种打印都按已保存的 SQL 重新取数。

### 在设计器测试 SQLite 连接

[sales.db](SqlParameters/sales.db) 随模板复制到程序目录。模板已配置 `Data Source=sales.db;Mode=ReadOnly`，无需填写绝对路径或安装数据库服务。

1. 选“按参数执行 SQL”，点“设计 → 报表设置 → 数据与连接 → 数据连接”，选中 `Sales`。
2. 点“测试连接”，再点“拉取表和视图”。勾选 `OrderItems`，点“导入所选表为数据源”，可看到 5 个原表字段。
3. 切到“数据源 → Items”，点“从 SQL 提取字段架构”，可看到查询返回的 `Name`、`Quantity`、`Amount` 三列。原有查询可以直接使用，无需先导入原表。

“试运行预览数据”按窗体传入的订单号和最少数量执行当前 SQL。用订单 `1002`、最少 `3` 件试运行原查询，应只返回便签纸。模板里仍保留原来的默认值。

### 报表维护 SQL，集成方传参

打开 [PrintButton_Click](SqlParameters/Views/DemoForm.cs)，选订单 `1001`、最少数量 `2` 后，打印按钮传入的值相当于下面两行。

```csharp
report.SetParameter("OrderId", 1001);
report.SetParameter("MinQuantity", 2);
```

在设计器的“报表设置 → 数据与连接 → 数据源 → Items”中，[订单模板](SqlParameters/orders.artsreport.json) 的**查询参数**决定每个值传给哪个 SQL 占位符。

| 报表参数名 | 查询参数的表达式 | SQL 参数名 | 本次值 |
| --- | --- | --- | --- |
| `OrderId` | `[Parameters.OrderId]` | `@OrderId` | 1001 |
| `MinQuantity` | `[Parameters.MinQuantity]` | `@MinQuantity` | 2 |

```sql
WHERE OrderId = @OrderId AND Quantity >= @MinQuantity
```

调用 `PrintAsync` 时，引擎按上表绑定参数并执行模板 SQL。点“预览”即可核对结果，笔记本 2 件、签字笔 3 件，合计 38.50 元。“打印…”需要确认，“静默打印”优先使用报表默认打印机，留空时使用系统默认打印机。

[SalesDatabase](SqlParameters/Data/SalesDatabase.cs) 为订单示例注册只读 SQLite 驱动，仅允许程序目录内的 `sales.db`。请只打开可信模板。设计器需要 WebView2。[仓储示例](../samples/Warehouse/README.md) 还演示了用同一单号取回表头和明细两张表。

## 仓储业务示例

[仓储单据中心](../samples/Warehouse/README.md)演示采购入库、销售出库和库存查询。选中一张单据，可以切换业务端注入和按单号查询两种方式。普通打印打开系统打印窗口，打印演练只检查页面，静默打印会向选定的实体打印机提交作业。

在 Windows 上从仓库根目录运行 `./demo/run.ps1 Warehouse`。如需离线验收，请运行 `./demo/run.ps1 Warehouse -VerifyDirectory .artifacts/warehouse-check` 并指定新的空目录。验收会生成 PDF、Excel、逐页 PNG 和工作台截图。

## 其他入口

- [WPF](Wpf/Views/MainWindow.xaml.cs) 和 [Avalonia](Avalonia/Views/MainWindow.axaml.cs) 的按钮直接绑定到窗口事件。WPF 使用包内置的 `FastReport.Report.PrintSettings.ShowDialog` 控制打印对话框。
- [Web 按钮](Web/wwwroot/app.js) 和 [后端接口](Web/Program.cs) 可通过 `dotnet run --project Web` 启动，访问 [本机页面](http://127.0.0.1:5188)。普通打印使用浏览器对话框，静默打印使用运行服务的电脑的默认打印机。
- [控制台](QuickStart/Program.cs) 执行 `dotnet run --project QuickStart`，生成带两行商品和合计的 PDF。
- [C++ 和 Rust 控制台](Native/README.md) 使用同一份销售数据和原生库导出 HTML 与 PDF。在本目录执行 `./Native/run.ps1 -NativeDirectory $native`，其中 `$native` 是原生库发布目录。
- [C++ 桌面](Cpp/README.md) 可使用 NuGet SDK 和进程内运行时，也可兼容旧版 DesktopHost，按钮事件在 [main.cpp](Cpp/main.cpp)。

静默打印会实际提交作业。WinForms 和 Avalonia 的普通和静默报表打印均从布局绘制，无需中间 PDF 或整页位图。Linux 和 macOS 的报表作业需要 CUPS 客户端与支持 PostScript 的队列或过滤器。请在目标设备上检查纸张、方向、页边距和实际出纸情况。

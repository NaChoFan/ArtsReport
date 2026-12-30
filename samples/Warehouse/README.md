# 采购入库与销售出库单据中心

这个 Windows WPF 示例用 SQLite 记录单据和库存，用 ArtsReport 设计、预览、导出和打印单据。可以用同一张单据、同一份模板，分别试验业务端注入数据和报表按单号查询。

## 独立运行

将整个 `samples/Warehouse` 目录复制到仓库外，保留 `Assets`、`Templates`、`Directory.Build.props` 和 `NuGet.Config`。在 Windows 上安装 .NET 8 SDK 和 Microsoft Edge WebView2 运行时，在复制后的目录中运行以下命令。

```powershell
dotnet run --project Demo.Warehouse.csproj
```

[项目文件](Demo.Warehouse.csproj) 通过 [NuGet.Config](NuGet.Config) 指定的 NuGet.org 还原 `ArtsReport.Wpf` 和 `ArtsReport.Data.Providers`，两个包均固定为 `0.1.0-preview.10`，无需编译 ArtsReport 源码。首次还原需要能访问 NuGet.org。在源码仓内运行时，SDK 选择还受仓库根目录的 `global.json` 约束。

## 从入库到出库

首次启动时，默认仓库有 48 种商品和 5 张单据。可以直接搜索“远帆”，选中 48 行的采购入库单，点击 **预览** 查看跨页效果。搜索“星桥”可以查看销售出库单。

要从零库存开始，打开 **连接设置 → 新建空白库**，指定一个新文件名，点击 **保存并连接**。新库包含商品档案，尚无单据。用同一种商品完成以下操作。

1. 点击 **新建入库**，填写供应商和经办人，选择“多功能复印纸”，点击 **添加商品**。输入数量 10、单价 119.50，点击 **确认入库**。单据金额应为 1,195.00 元。
2. 点击 **新建出库**，填写客户和经办人，添加同一商品。输入数量 3、单价 139.00，点击 **确认出库**。本单金额为 417.00 元，再次录单时可看到该商品剩余 7 箱。
3. 在左侧按入库或出库筛选，输入部分单号或往来单位名称。选中单据后，右侧显示商品明细和合计。点击 **刷新** 可重读当前库。

[过账逻辑](Data/WarehouseStore.cs) 在一个事务中保存单头、明细并更新库存。数量须为正整数，单价须为正数、最多两位小数，数据库按分保存金额。任一行库存不足会回滚整单。

## 连接和模板

- **打开已有库** 用于切换到这个示例创建的 SQLite 库。**测试连接** 会只读检查已有库的报表视图。对新文件，只有 **保存并连接** 才会建库。**使用示例库** 可切回默认库，也需保存生效。
- 切换成功后，单据、过账和报表共用所选库，界面切到 **只传单号** 并清除上次选择的设备。默认库为 `%LOCALAPPDATA%\ArtsReport\Warehouse\warehouse.db`，同目录的 `database.path` 记录上次保存的库路径。
- 选中示例单据，在 **报表取数** 选择 **业务数据注入** 或 **只传单号**，点击 **报表设计**。前者直接注入单头和明细，后者用所选单号执行模板中的两条 SQL。按 F5 查看打开设计器时取得的记录。更换单据或修改数据后，请重新打开设计器取数。
- 入库使用 [Receipt.artsreport.json](Templates/Receipt.artsreport.json)，出库使用 [Issue.artsreport.json](Templates/Issue.artsreport.json)。实际编辑的是 `%LOCALAPPDATA%\ArtsReport\Warehouse\Templates` 下的副本，切换数据库时沿用。**恢复模板** 会备份当前类型的副本为 `.bak`，再恢复内置版式。

## 配置一次连接，之后只传业务单号

先在工作台保存数据库连接，复制或记下已过账的单号。下面的命令不打开工作台，直接使用上次保存的连接和当前模板生成 PDF。将示例单号替换成你的单号，目标文件须为新文件。

```powershell
dotnet run --project Demo.Warehouse.csproj -- --pdf RK202612280005 .\入库单.pdf
```

入库、出库使用同一命令。应用根据单号选择模板，报表通过 `@Number` 参数查询两张视图，无需传入单头、明细或连接字符串。连接失效时命令失败，避免误用其他库的同号单据。

## 在 WPF 中接入

[WarehouseReports](Reporting/WarehouseReports.cs)、[WarehouseStore](Data/WarehouseStore.cs) 和 [WarehousePrinter](Printing/WarehousePrinter.cs) 是示例中的业务类。它们封装了 NuGet 包提供的 `ArtsReport.Wpf.Report`。以下代码可放在示例项目内，从 WPF 界面线程调用。传入已初始化的仓库路径、可写的模板目录和一张已有单据的单号。

```csharp
using Demo.Warehouse.Data;
using Demo.Warehouse.Reporting;

static async Task PreviewAsync(string databasePath, string templateDirectory,
    string number, bool useSql)
{
    var reports = new WarehouseReports(templateDirectory, databasePath);
    reports.Initialize();

    if (useSql)
    {
        using var report = await reports.CreateByNumberAsync(number);
        await report.ShowAsync();
        return;
    }

    var document = new WarehouseStore(databasePath).GetDocument(number);
    using var injected = await reports.CreateInjectedAsync(document);
    await injected.ShowAsync();
}
```

### 为设计器准备模拟数据

工作台调用 `await reports.DesignAsync(document, useSql)`。业务端也可以分别传入自行构造的模拟单据或示例库已有的单号。下面两行按需选用。

```csharp
// 模拟单据无需过账。设计器得到 Header 和 Lines 两张表。
await reports.DesignAsync(sampleDocument, useSql: false);

// 只传模拟参数。宿主提供只读连接，报表引擎自动绑定 @Number 并执行两条模板查询。
await reports.DesignByNumberAsync(number);
```

[WarehouseSnapshot.PreviewAsync](Reporting/WarehouseSnapshot.cs) 将两张表及 `Number` 交给 `SetDesignerPreviewDataAsync`，然后打开设计器。只传单号时通过 `ReportDataService.ResolveAsync` 读取当前库，单号不存在或查询未获授权时提示失败。临时记录、模拟单号与连接路径均不随模板保存。工作台预览、导出和打印会按当前取数方式重新准备。

### 业务数据注入

已有业务对象或 API 返回值时，业务端组装 `StockDocument` 后调用 `CreateInjectedAsync`。上例中的 `GetDocument` 可以换成自己的取数逻辑。报表收到一行单头和按 `LineNo` 排序的明细，运行时无需数据库连接。[WarehouseSnapshot.Bind](Reporting/WarehouseSnapshot.cs) 通过以下 API 注册两个 JSON 数组。

```csharp
report.RegisterJsonData("Header", JsonSerializer.Serialize(Header(document)));
report.RegisterJsonData("Lines", JsonSerializer.Serialize(Lines(document)));
```

### 只传单号

[WarehouseSession](Services/WarehouseSession.cs) 在连接生效时创建 `WarehouseReports`，后续每次调用 `CreateByNumberAsync(number)` 只需要单号。宿主先查询单据类型以选择模板，再为报表设置参数和只读连接工厂。

```csharp
report.SetParameter("Number", number);
report.CreateDbConnection = _queries.OpenConnection;
```

模板用 `[Parameters.Number]` 绑定 SQL 输入参数 `@Number`。两种取数方式使用相同的字段，单价、行金额和总金额都以两位小数文本显示。

| 模板数据源 | SQLite 视图 | 查询条件 |
| --- | --- | --- |
| `Header` | `ReportHeader` | `WHERE Number = @Number` |
| `Lines` | `ReportLines` | `WHERE Number = @Number ORDER BY LineNo` |

数据库路径由宿主保存，设计器仅接收预览快照。示例关闭模板脚本执行，并在加载时校验 `Warehouse` 连接、两条 SQL 和 `Number` 参数。接入其他业务表时，请同步调整[视图与字段](Data/WarehouseSchema.cs)、[查询校验](Reporting/WarehouseQueries.cs)、模板和注入映射。

## 导出与打印

点击 **导出 PDF** 或 **导出 Excel** 选择文件位置。代码中对已绑定的 `report` 调用 `await report.RenderAsync(RenderFormat.Pdf)` 或 `await report.RenderAsync(RenderFormat.Xlsx)`，将返回值的 `Content` 写入文件，详见[工作台操作](ViewModels/WorkspaceViewModel.Actions.cs)。

工作台有三个独立操作，打印前请核对单据、设备和份数（1 至 99）。

- **打印…** 或 **Ctrl+P** 打开 Windows 打印对话框。选择实体打印机并确认即可提交纸质单据。选择 **Microsoft Print to PDF** 时，确认后需要指定保存位置，只生成 PDF 文件。
- **静默打印** 直接提交到指定队列，不再弹窗确认。未选择设备或选择常见 PDF、XPS、传真等虚拟队列时，按钮不可用。提交前还会检查实际驱动和端口。
- **打印演练** 只渲染页面，状态栏显示页数、份数和“未提交打印队列”。可以在没有打印机的环境下使用。

示例代码演练静默打印两份。需要普通打印时传入 `silent: false, rehearsal: false`，只有明确指定设备并打算直接提交时才使用 `silent: true, rehearsal: false`。

```csharp
using var report = await reports.CreateByNumberAsync(number);
var result = await new Demo.Warehouse.Printing.WarehousePrinter()
    .PrintAsync(report, number, printerName: null, copies: 2,
        silent: true, rehearsal: true);
```

提交成功只表示作业交给了打印系统，重试前请核对队列和实际出纸情况。预览窗口内的打印由 SDK 单独处理。

## 无设备验收

使用 `--verify <空目录>` 在独立目录中执行验收。以下 PowerShell 命令为每次运行生成新路径，程序会拒绝非空目录。

```powershell
$output = Join-Path $env:TEMP ("ArtsReport-Warehouse-" + [guid]::NewGuid())
dotnet run --project Demo.Warehouse.csproj -- --verify $output
if ($LASTEXITCODE -ne 0) { throw "验收未通过，请检查 $output" }
Get-Content (Join-Path $output "summary.txt") -Encoding UTF8
```

验收会用相同单号、不同单头和明细核对两种设计数据的来源及保存隔离，对比入库单、出库单和跨页单的两种输出结果，检查模板保存与恢复、切库、库存回滚和打印演练。目录中保留 `summary.txt`、PDF、XLSX、逐页 PNG 及工作台截图。该命令不向打印机发送作业，实体设备和驱动的出纸效果仍需现场确认。

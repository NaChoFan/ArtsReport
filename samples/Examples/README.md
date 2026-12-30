# ArtsReport 进阶示例

先看 [SalesExport.cs](Export/SalesExport.cs)。它把两行商品放进[销售单模板](../../demo/templates/sales.artsreport.json)，返回可以下载或写入文件的字节。

在仓库根目录运行。无参数时验证 JSON、XML 和 FRX 三种模板。指定文件名时只生成对应文件，`list` 列出所有文件名，`all` 生成全部 56 个文件。

```powershell
dotnet run --project samples/Examples
dotnet run --project samples/Examples -- sales.pdf
dotnet run --project samples/Examples -- list
dotnet run --project samples/Examples -- all
```

[Program.cs](Program.cs) 中的每个文件名直接对应一个示例方法。生成的文件保存在当前目录下新建的 `output/examples-*` 目录。打印、邮件和 Webhook 示例均为离线演练。

| 想要的效果 | 调用 | 可运行源码 |
| --- | --- | --- |
| 从文件创建报表 | `using var report = await Report.FromFileAsync(templatePath);` | [加载模板](Export/SalesExport.cs) |
| 填入多行商品 | `report.RegisterJsonData("Items", json);` | [JSON 数组](Export/SalesExport.cs) |
| 用 C# 对象集合填表 | `report.RegisterData(rows, "Items");` | [商品列表](Layout/PagePreview.cs) |
| 修改本次报表标题 | `report.SetParameter("Caption", caption);` | [传入标题](Export/SalesExport.cs) |
| 获取 PDF 字节 | `var pdf = await report.RenderAsync(RenderFormat.Pdf);`，读取 `pdf.Content` | [导出 PDF](Export/SalesExport.cs) |
| 更换文件格式 | 把 `RenderFormat.Pdf` 换成 `RenderFormat.Xlsx` 或 `RenderFormat.Html` | [导出 31 种格式](Export/SalesExport.cs) |
| 只看首页图片 | `var pages = await report.PrepareAsync(pagesLimit: 1);`，再调用 `await report.RenderPageAsync(pages, pageIndex: 0);` | [生成 PNG](Layout/PagePreview.cs) |

## 复制到自己的 .NET 8 项目

1. 在项目目录运行 `dotnet add package ArtsReport.Integration --version 0.1.0-preview.10`。只有 [ExternalSources.cs](Data/ExternalSources.cs) 额外需要 `Microsoft.Data.Sqlite` 9.0.7。
2. 复制所选示例的 C# 文件。如果代码从文件读取模板，将 [templates](../../demo/templates) 复制到你的项目目录，并在项目文件中加入下列配置。

```xml
<ItemGroup>
  <None Update="templates/*" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

3. 以 [SalesExport.cs](Export/SalesExport.cs) 为例，在启用隐式引用的控制台项目中运行以下代码。它会在当前目录写入或覆盖 `sales.xlsx`。

```csharp
using ArtsReport.Rendering;
using Demo.Examples.Export;

byte[] file = await SalesExport.ExportSalesAsync(RenderFormat.Xlsx, "杭州门店销售单");
await File.WriteAllBytesAsync("sales.xlsx", file);
```

## 模板读写与转换

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| FRX 转 XML 模板并往返校验 | [`ConvertFrxToXmlAsync`](Templates/TemplateConversion.cs) | `frxTemplatePath`, `expectedDataSourceName` | `converted.artsreport.xml` |
| Base64 存取模板并编程改样式 | [`EditStoredTemplateAsync`](Templates/TemplateStorage.cs) | `titleForegroundHex`, `boldTitle` | `edited.artsreport.json` |

## 数据绑定与查询

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| DataTable 与 DataView 条件筛选 | [`PrintSelectedOrdersAsync`](Data/FilteredOrders.cs) | `minUnitPrice`, `caption` | `filtered.html` |
| 合并 CSV、XML、REST 与 SQLite 四路源 | [`MergeSalesChannelsAsync`](Data/ExternalSources.cs) | `cashierAmount` | `channels.html` |
| DataSet 外键主从关系报表 | [`PrintOrdersByCustomerAsync`](Data/CustomerOrders.cs) | `cancellationToken` | `customers.html` |
| 嵌套业务对象与子集合绑定 | [`BindOrderLinesAsync`](Data/NestedOrders.cs) | `maxNestingLevel` | `nested.html` |

## 报表组件

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| 多组件组合绘制物流发货标签 | [`DrawShippingLabelAsync`](Components/ShippingLabel.cs) | `trackingNumber`, `postalCode`, `freightPaid` | `label.html` |
| 26 种条码、二维码与 GS1 对比 | [`PrintProductCodesAsync`](Components/ProductBarcodes.cs) | `code128Value`, `qrCodeText` | `codes.html` |
| 8 种内置商业图表对比 | [`CompareChartTypesAsync`](Components/SalesCharts.cs) | `showLegend` | `charts.html` |
| 门店 × 月份动态交叉表矩阵 | [`SummarizeByStoreAndMonthAsync`](Components/SalesMatrix.cs) | `showTotals`, `emptyCellText` | `matrix.html` |
| 合并表头表格与内联签收回执子报表 | [`BuildOrderWithReceiptAsync`](Components/OrderTable.cs) | `orderTitle`, `quantity` | `receipt.html` |

## 排版、分页与断打

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| 保存并离线重开 FPX 准备快照 | [`ReopenCompressedPagesAsync`](Layout/PreparedSnapshot.cs) | `caption`, `compress` | `snapshot.pdf` |
| 限制排版页数并生成首屏 PNG | [`RenderFirstPageAsync`](Layout/PagePreview.cs) | `totalRows`, `pageLimit` | `first-page.png` |
| 刷新页面并追加合并多张单据 | [`RefreshAndAppendPagesAsync`](Layout/PageRefresh.cs) | `firstOrderCaption`, `secondOrderCaption` | `combined.pdf` |
| 过滤、排序、分组小计与条件高亮 | [`CalculateProductSubtotalsAsync`](Layout/GroupedSales.cs) | `highlightThreshold` | `groups.html` |
| 双遍总页数、水印、镜像边距与 PDF 书签 | [`AddBookmarksAndWatermarkAsync`](Layout/PageNavigation.cs) | `watermarkText`, `enableWatermark` | `bookmarks.pdf` |
| 拦截异常数据主动 Abort 并重排 | [`AbortInvalidOrderAsync`](Layout/CancelledOrder.cs) | `cancellationToken` | `retry.html` |
| 跨页重复表头、命名样式与页尾回跳 | [`PaginateLongOrderAsync`](Layout/RepeatedHeaders.cs) | `rowCount` | `multipage.html` |
| 旧纸断打 / 续打（跳过已印行与上方保护） | [`RenderContinuationPageAsync`](Layout/ContinuationPrint.cs) | `totalRows`, `skipRows`, `startRow`, `topMillimeters`, `rowHeightMillimeters` | `continuation-page.png` |

## 脚本与表达式诊断

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| StartReport 事件与可信 C# 计算折扣 | [`CalculateDiscountAsync`](Scripting/OrderEvents.cs) | `discountRate` | `discount.html` |
| 精准定位错误表达式的组件与路径 | [`LocateInvalidExpressionAsync`](Scripting/ExpressionDiagnosis.cs) | `invalidExpression` | `diagnosis.txt` |

## 导出、安全选项、演练与传输

| 要做什么 | 直接看这个方法 | 主要参数 | 运行参数 |
| --- | --- | --- | --- |
| 导出销售发货单（支持全部 31 种格式） | [`ExportSalesAsync`](Export/SalesExport.cs) | `format`, `caption` | `sales.pdf` / `sales.xlsx` / … |
| Excel 冻结窗格、页签色与打印缩放 | [`FreezeWorksheetHeadersAsync`](Export/WorkbookOptions.cs) | `frozenRowCount`, `frozenColumnCount`, `tabColorHex`, `fitToPage` | `frozen.xlsx` |
| 带打开密码与权限控制的加密 PDF | [`ExportPasswordProtectedPdfAsync`](Export/PdfAccess.cs) | `userPassword`, `ownerPassword`, `allowPrint` | `protected.pdf` |
| 页码校验与整份报表离线打印演练（不出纸） | [`ValidatePrintSettingsAsync`](Export/PrintRehearsal.cs) | `pageRange`（仅校验）, `copies` | `print-check.txt` |
| 文件、邮件与 Webhook 传输管线 | [`InspectDeliveryAsync`](Export/OfflineDelivery.cs) | `recipient`, `attachmentFileName` | `delivery.txt` |

## 支持的全部 31 种导出文件名（`SalesExport`）

- 网页与打印文档：`sales.html`、`sales.pdf`
- 电子表格与数据交换：`sales.xlsx`、`sales.ods`、`sales.csv`、`sales.xml`、`sales.json`
- 文字处理：`sales.docx`、`sales.odt`、`sales.rtf`
- 矢量与位图：`sales.svg`、`sales.png`、`sales.jpeg`、`sales.webp`、`sales.bmp`、`sales.tiff`、`sales.gif`、`sales.emf`
- 演示文稿：`sales.pptx`、`sales.odp`
- 固定版面与归档：`sales.xps`、`sales.xaml`、`sales.ps`、`sales.tex`、`sales.mht`
- 平面数据与设备文件：`sales.dbf`、`sales.txt`、`sales.zpl`、`sales.ppml`、`sales.dxf`、`sales.hpgl`

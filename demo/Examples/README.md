# 按场景查找报表示例

下表列出每个示例的入口方法、参数和输出文件。将代码移入自己的项目时，请一并检查所用 NuGet 包及 [模板目录](../templates/) 中的文件。首次运行和构建步骤见 [示例指南](../README.md)。

在根目录执行以下命令。将 `matrix.html` 换成表中“运行参数”列的文件名，即可运行其他示例。

```powershell
./demo/run.ps1 Smoke -Example matrix.html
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
| 离线打印参数校验与演练（不出纸） | [`ValidatePrintSettingsAsync`](Export/PrintRehearsal.cs) | `pageRange`, `copies`, `duplex` | `print-check.txt` |
| 文件、邮件与 Webhook 传输管线 | [`InspectDeliveryAsync`](Export/OfflineDelivery.cs) | `recipient`, `attachmentFileName` | `delivery.txt` |

## SalesExport 的导出文件名

- 网页与打印文档：`sales.html`、`sales.pdf`
- 电子表格与数据交换：`sales.xlsx`、`sales.ods`、`sales.csv`、`sales.xml`、`sales.json`
- 文字处理：`sales.docx`、`sales.odt`、`sales.rtf`
- 矢量与位图：`sales.svg`、`sales.png`、`sales.jpeg`、`sales.webp`、`sales.bmp`、`sales.tiff`、`sales.gif`、`sales.emf`
- 演示文稿：`sales.pptx`、`sales.odp`
- 固定版面与归档：`sales.xps`、`sales.xaml`、`sales.ps`、`sales.tex`、`sales.mht`
- 平面数据与设备文件：`sales.dbf`、`sales.txt`、`sales.zpl`、`sales.ppml`、`sales.dxf`、`sales.hpgl`

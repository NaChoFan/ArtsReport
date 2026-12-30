# ArtsReport 示例

[最小集成示例](../demo/README.md)提供选文件、设计、预览、打印和静默打印。需要接入业务数据时，可直接查看以下项目。

- [外部模板和 JSON 数据](DllReference/Program.cs)
- [批量导出与三种模板格式验证](Examples/README.md)
- [仓储单据与 SQLite 取数](Warehouse/README.md)

## 内容

- [区域销售明细](templates/regional-sales.frx)由设计器从空白创建。由宿主通过 `openWithPreviewData` 一并传入模板和[九笔模拟订单](data/regional-sales.preview.json)，按 F5 选择华南，应显示三行，小计 486 元。

- [数据带字段示例](fastreport/data-band-fields.frx)内置两张合成表。按 F5 可查看页眉的“基本信息”和 `Data1` 逐行读取的两条“处方明细”。两表均有“药品名称”列，可同时放置 `[处方明细.药品名称]` 和 `[基本信息.药品名称]` 核对取值。

- [普通表格中的复选框和文本](fastreport/advanced-table-cell-objects.frx)以合成盘点单演示子项相对合并格定位、正文共存及覆盖格保存。事件仅供往返校验，示例无需开启脚本执行。

- `integration-refresh/`：普通DLL重新准备新数据与NeedRefresh请求标记；桌面原位刷新见WPF/Avalonia适配器。

- `integration-prepared-source/`：普通DLL接入时区分模板和历史FPX加载，内存保存/重开及显式重新准备；不依赖Web服务或设备。

- `templates/invoice.artsreport.json`：ArtsReport JSON 模板示例。
- `templates/basic.frx`：FastReport FRX 基础导入示例。
- `fastreport/advanced-chart-series.frx`：真实 FastReport 风格的嵌套多系列图表兼容回归样本。
- `fastreport/advanced-subreport-page.frx`：FastReport 内部 ReportPage 子报表导入、展开和写回样本。
- `fastreport/advanced-child-band.frx`：FastReport 多级 ChildBand 父记录跟随与嵌套写回样本。
- `fastreport/advanced-overlay-band.frx`：FastReport 每物理页背景 OverlayBand 分页与往返样本。
- `fastreport/advanced-container-object.frx`：FastReport 多级 ContainerObject 相对坐标、增长、渲染与往返样本。
- `data/invoice-items.json`：JSON 数据源示例。
- `native/`：Native C ABI 的 C# P/Invoke 和 C 调用示例。

## 当前可验证链路

- JSON / XML 模板读写。
- FRX 基础导入与嵌套 SeriesData 多系列图表往返。
- Object / JSON / SQL 数据源解析。
- Band 布局分页。
- HTML 预览渲染。
- PDF 初版导出。
- WebAssembly 设计器 MVP。
- Avalonia WebView 桌面宿主。
- Native C ABI 打印机查询、HTML 预览和 PDF 导出示例。

using System.IO;
using Demo.Examples.Components;
using Demo.Examples.Data;
using Demo.Examples.Export;
using Demo.Examples.Layout;
using Demo.Examples.Scripting;
using Demo.Examples.Templates;
using ArtsReport.Rendering;

namespace Demo.Examples.Catalog;

/// <summary>
/// 集中维护 ArtsReport 全部离线可运行的功能示例目录，为桌面端、Web 端和命令行工具提供一致的元数据与执行入口。
/// 每个条目的实际报表代码均独立保存在 <c>demo/Examples/</c> 对应子目录的源文件中，不含任何演示外壳代码。
/// </summary>
public static class ExampleCatalog
{
    private static readonly IReadOnlyList<string> AllRenderFormats =
        Enum.GetNames<RenderFormat>();

    /// <summary>
    /// 获取面向交互式演示台（桌面端 / Web 端）展示的 25 个核心场景示例。
    /// 其中“导出销售发货单”将全部 31 种 <see cref="RenderFormat"/> 收敛为可在线切换的枚举参数，避免导航列表冗长重复。
    /// </summary>
    public static IReadOnlyList<ExampleDescriptor> CoreExamples { get; } = BuildCoreExamples();

    /// <summary>
    /// 获取面向命令行批量生成（<c>Demo.Smoke</c>）的全部离线示例清单，包含 25 个场景示例与 31 种格式的独立导出项。
    /// </summary>
    public static IReadOnlyList<ExampleDescriptor> AllCliExamples { get; } = BuildCliExamples();

    /// <summary>
    /// 按唯一标识或默认输出文件名查找命令行示例（忽略大小写）。
    /// </summary>
    /// <param name="key">示例 ID（例如 <c>components-matrix</c>）或默认文件名（例如 <c>matrix.html</c>）。</param>
    /// <returns>匹配的示例描述符；未找到时返回 <see langword="null"/>。</returns>
    public static ExampleDescriptor? FindCliExample(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        string trimmed = key.Trim();
        return AllCliExamples.FirstOrDefault(item =>
            string.Equals(item.DefaultFileName, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 构建 25 个核心交互场景描述符，每个条目完整说明用途、参数、预期效果和真实源码来源。
    /// </summary>
    /// <returns>按业务学习路径排序的示例集合。</returns>
    private static IReadOnlyList<ExampleDescriptor> BuildCoreExamples()
    {
        return
        [
            // ==================== 模板读写与转换 ====================
            new ExampleDescriptor
            {
                Id = "template-frx-to-xml",
                Category = ExampleCategory.Templates,
                Title = "FRX 转 XML 模板并往返校验",
                ApiSignature = "Report.FromFileAsync(frxPath) → report.SaveAsync(stream, \".artsreport.xml\")",
                Summary = "加载存量 FastReport (.frx) 模板并无损转换为 ArtsReport XML 模板，再从内存流重新加载核验数据源是否存在。",
                ExpectedEffect = "生成 converted.artsreport.xml 可编辑模板文件（保留页面、带、组件与字段定义，不含运行数据）。",
                DefaultFileName = "converted.artsreport.xml",
                SourceResourceName = "Examples.TemplateConversion.cs",
                SourceFileDisplayName = "Examples/Templates/TemplateConversion.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "expectedDataSourceName",
                        DisplayName = "核验数据源名",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        Required = false,
                        DefaultValue = "Items",
                        Description = "转换后重新加载时用于校验必须存在的数据源名称；留空则跳过数据源核验。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string expected = ExampleParameterReader.GetString(args, "expectedDataSourceName", "Items", allowEmpty: true);
                    byte[] bytes = await TemplateConversion.ConvertFrxToXmlAsync(null, expected, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"FRX 已无损转换为 XML 模板并通过往返校验（{bytes.Length:N0} 字节）。",
                        "converted.artsreport.xml",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "template-base64-storage",
                Category = ExampleCategory.Templates,
                Title = "Base64 存取模板并编程改样式",
                ApiSignature = "report.SaveToStringBase64Async(...) → Report.FromStringAsync(...) → report.FindObject(\"Caption\")",
                Summary = "演示将模板序列化为 Base64 字符串模拟入库存储，读回后按名称定位组件修改粗体与配色，再导出 JSON 模板。",
                ExpectedEffect = "生成 edited.artsreport.json，其中名为 Caption 的标题组件已应用指定粗体和十六进制前景色。",
                DefaultFileName = "edited.artsreport.json",
                SourceResourceName = "Examples.TemplateStorage.cs",
                SourceFileDisplayName = "Examples/Templates/TemplateStorage.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "titleForegroundHex",
                        DisplayName = "标题前景色",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "#145A78",
                        Description = "修改后标题文字的十六进制颜色（例如 #145A78、#B42318）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "boldTitle",
                        DisplayName = "标题加粗",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "是否将 Caption 标题文本框的 Bold 属性设为 true。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string color = ExampleParameterReader.GetString(args, "titleForegroundHex", "#145A78");
                    bool bold = ExampleParameterReader.GetBool(args, "boldTitle", true);
                    byte[] bytes = await TemplateStorage.EditStoredTemplateAsync(color, bold, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已完成 Base64 往返并修改标题样式（颜色 {color}，加粗={bold}）。",
                        "edited.artsreport.json",
                        bytes);
                }
            },

            // ==================== 数据绑定与查询 ====================
            new ExampleDescriptor
            {
                Id = "data-filtered-datatable",
                Category = ExampleCategory.Data,
                Title = "DataTable 与 DataView 条件筛选",
                ApiSignature = "report.RegisterData(DataView view, \"Items\")",
                Summary = "使用 ADO.NET DataTable 与 DataView.RowFilter 过滤明细行，只把满足单价条件的商品交付报表排版。",
                ExpectedEffect = "生成 filtered.html，仅展示单价 >= 阈值的商品行（默认 10 元时过滤掉 4 元签字笔）。",
                DefaultFileName = "filtered.html",
                SourceResourceName = "Examples.FilteredOrders.cs",
                SourceFileDisplayName = "Examples/Data/FilteredOrders.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "minUnitPrice",
                        DisplayName = "最低单价阈值（元）",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "10",
                        Description = "只保留单价大于或等于此值的商品；内置数据含 4 元、15 元、68 元三件商品。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "报表标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "单价满 10 元的商品明细",
                        Description = "传入模板 Parameters.Caption 的运行时标题文本。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    decimal minPrice = ExampleParameterReader.GetDecimal(args, "minUnitPrice", 10m, 0m, 100000m);
                    string caption = ExampleParameterReader.GetString(args, "caption", "单价满 10 元的商品明细");
                    byte[] bytes = await FilteredOrders.PrintSelectedOrdersAsync(minPrice, caption, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已按单价 >= {minPrice} 元完成 DataView 筛选并生成 HTML。",
                        "filtered.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "data-external-sources",
                Category = ExampleCategory.Data,
                Title = "合并 CSV、XML、REST 与 SQL 四路数据源",
                ApiSignature = "new ReportDataService().ResolveAsync(document, ReportDataResolveOptions)",
                Summary = "通过宿主受控的 ReportDataResolveOptions 离线解析 CSV、XML、模拟 REST 与内存 SQLite 四种异构数据并合并渲染。",
                ExpectedEffect = "生成 channels.html，将门店、仓库、网店与收银台四路渠道记录合并展示在同一明细表中。",
                DefaultFileName = "channels.html",
                SourceResourceName = "Examples.ExternalSources.cs",
                SourceFileDisplayName = "Examples/Data/ExternalSources.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "cashierAmount",
                        DisplayName = "SQL 参数 @amount（元）",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "18",
                        Description = "注入到内存 SQLite 参数化查询 SELECT '便签纸' AS Name, @amount AS Amount 中的整数金额。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int amount = ExampleParameterReader.GetInt(args, "cashierAmount", 18, 1, 100000);
                    byte[] bytes = await ExternalSources.MergeSalesChannelsAsync(amount, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已合并 CSV/XML/REST/SQLite 四路数据（收银台金额={amount} 元）。",
                        "channels.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "data-dataset-master-detail",
                Category = ExampleCategory.Data,
                Title = "DataSet 外键主从关系报表",
                ApiSignature = "report.RegisterData(DataSet, \"Sales\", enableAllTables: true) + relation.Enabled = true",
                Summary = "注册带 DataRelation 外键的客户表与订单表，显式启用关系并配置父子数据带，自动实现主从嵌套输出。",
                ExpectedEffect = "生成 customers.html：上海门店下列出 AR-001 和 AR-003，杭州门店下列出 AR-002。",
                DefaultFileName = "customers.html",
                SourceResourceName = "Examples.CustomerOrders.cs",
                SourceFileDisplayName = "Examples/Data/CustomerOrders.cs",
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    byte[] bytes = await CustomerOrders.PrintOrdersByCustomerAsync(token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        "已按 DataSet 外键关系生成客户-订单主从报表 HTML。",
                        "customers.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "data-nested-objects",
                Category = ExampleCategory.Data,
                Title = "嵌套业务对象与子集合绑定",
                ApiSignature = "report.RegisterData(orders, \"Shop.Orders\", maxNestingLevel: 2)",
                Summary = "直接绑定包含 Lines 子集合的 C# 订单对象数组，通过 referenceName 路径与展开深度渲染主从明细。",
                ExpectedEffect = "生成 nested.html：自动展开 AR-001 下的两件商品和 AR-002 下的一件商品，无需手工维护外键。",
                DefaultFileName = "nested.html",
                SourceResourceName = "Examples.NestedOrders.cs",
                SourceFileDisplayName = "Examples/Data/NestedOrders.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "maxNestingLevel",
                        DisplayName = "对象展开最大深度",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "控制对象图递归展开层数（1～5）；2 表示展开订单及其直接子集合 Lines。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int depth = ExampleParameterReader.GetInt(args, "maxNestingLevel", 2, 1, 5);
                    byte[] bytes = await NestedOrders.BindOrderLinesAsync(depth, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已按最大嵌套深度 {depth} 绑定对象图并生成 HTML。",
                        "nested.html",
                        bytes);
                }
            },

            // ==================== 报表组件 ====================
            new ExampleDescriptor
            {
                Id = "components-shipping-label",
                Category = ExampleCategory.Components,
                Title = "多组件组合绘制物流发货标签",
                ApiSignature = "ContainerObject + Shape / RichText / CellularText / Line / ZipCode / CheckBox / Picture",
                Summary = "演示如何在毫米坐标系容器内组合 7 类常用可视化组件，绘制标准物流发货联。",
                ExpectedEffect = "生成 label.html，可直观查看圆角横幅、HTML 富文本、分格运单号、虚线、邮编框、复选框与内嵌图。",
                DefaultFileName = "label.html",
                SourceResourceName = "Examples.ShippingLabel.cs",
                SourceFileDisplayName = "Examples/Components/ShippingLabel.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "trackingNumber",
                        DisplayName = "分格运单号",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "AR20261226",
                        Description = "逐字填入 CellularTextObject 网格的运单编号（建议 8～12 个字符）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "postalCode",
                        DisplayName = "邮政编码",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "200001",
                        Description = "ZipCodeObject 渲染的 6 位邮政编码数字。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "freightPaid",
                        DisplayName = "运费已付勾选",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "控制“运费已付”复选框的勾选状态。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string tracking = ExampleParameterReader.GetString(args, "trackingNumber", "AR20261226");
                    string postal = ExampleParameterReader.GetString(args, "postalCode", "200001");
                    bool paid = ExampleParameterReader.GetBool(args, "freightPaid", true);
                    byte[] bytes = await ShippingLabel.DrawShippingLabelAsync(tracking, postal, paid, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已绘制物流发货标签（运单号 {tracking}，邮编 {postal}）。",
                        "label.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "components-barcodes",
                Category = ExampleCategory.Components,
                Title = "26 种条码、二维码与 GS1 码制对比",
                ApiSignature = "new BarcodeObject { Kind = BarcodeKind.*, Value = ..., ShowText = ... }",
                Summary = "一次性分页展示全部 26 种内置条码与二维码（Code128、EAN/UPC、QR、DataMatrix、PDF417、GS1 DataBar 等）。",
                ExpectedEffect = "生成 3 页 codes.html 对比图，可修改 Code128 与 QRCode 内容实时观察编码变化。",
                DefaultFileName = "codes.html",
                SourceResourceName = "Examples.ProductBarcodes.cs",
                SourceFileDisplayName = "Examples/Components/ProductBarcodes.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "code128Value",
                        DisplayName = "Code128 编码值",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "AR-2026-001",
                        Description = "Code128 一维码的内容字符串（ASCII 字符）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "qrCodeText",
                        DisplayName = "QR 二维码内容",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "ArtsReport / AR-2026-001",
                        Description = "QRCode 编码内容，支持中文、链接或业务单号。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string code128 = ExampleParameterReader.GetString(args, "code128Value", "AR-2026-001");
                    string qrText = ExampleParameterReader.GetString(args, "qrCodeText", "ArtsReport / AR-2026-001");
                    byte[] bytes = await ProductBarcodes.PrintProductCodesAsync(code128, qrText, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        "已生成全部 26 种一维码与二维码对比页面。",
                        "codes.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "components-charts",
                Category = ExampleCategory.Components,
                Title = "8 种内置商业图表对比",
                ApiSignature = "new ChartObject { Kind = ChartKind.*, CategoryExpression = ..., ValueExpression = ... }",
                Summary = "绑定同一份月度销售 JSON，按两列排布对比柱状、折线、饼图、面积、堆积、圆环、雷达与横条 8 种图表。",
                ExpectedEffect = "生成 charts.html，直观比较不同 ChartKind 的渲染效果与图例展示。",
                DefaultFileName = "charts.html",
                SourceResourceName = "Examples.SalesCharts.cs",
                SourceFileDisplayName = "Examples/Components/SalesCharts.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "showLegend",
                        DisplayName = "显示图例",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "控制 8 个图表是否统一展示图例说明。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    bool showLegend = ExampleParameterReader.GetBool(args, "showLegend", true);
                    byte[] bytes = await SalesCharts.CompareChartTypesAsync(showLegend, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成 8 种销售图表对比页（显示图例={showLegend}）。",
                        "charts.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "components-matrix",
                Category = ExampleCategory.Components,
                Title = "门店 × 月份交叉表（动态透视矩阵）",
                ApiSignature = "new MatrixObject { RowExpression = ..., ColumnExpression = ..., AggregateKind = Sum }",
                Summary = "声明行维度（门店）、列维度（月份）和求和度量，由引擎根据实际数据动态展开网格并自动汇总。",
                ExpectedEffect = "生成 matrix.html：上海 01 月两笔记录（30+12）自动聚合为 42.00，全表总计 112.00，空位显示占位符。",
                DefaultFileName = "matrix.html",
                SourceResourceName = "Examples.SalesMatrix.cs",
                SourceFileDisplayName = "Examples/Components/SalesMatrix.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "showTotals",
                        DisplayName = "显示行/列合计",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "同时控制 ShowRowTotals 与 ShowColumnTotals 开关。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "emptyCellText",
                        DisplayName = "空单元格占位符",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        Required = false,
                        DefaultValue = "—",
                        Description = "某门店在某月无销售记录时显示的文本（例如 — 或 0.00）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    bool showTotals = ExampleParameterReader.GetBool(args, "showTotals", true);
                    string emptyText = ExampleParameterReader.GetString(args, "emptyCellText", "—", allowEmpty: true);
                    byte[] bytes = await SalesMatrix.SummarizeByStoreAndMonthAsync(showTotals, emptyText, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成门店×月份交叉表 HTML（合计={showTotals}，空位=“{emptyText}”）。",
                        "matrix.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "components-table-subreport",
                Category = ExampleCategory.Components,
                Title = "合并表头表格与内联签收回执子报表",
                ApiSignature = "TableObject (ColumnSpan = 2) + SubreportObject { InlineReport = ... }",
                Summary = "构建带跨列合并表头的静态表格，并在同一页面嵌入无需外部文件的内联签收回执子报表。",
                ExpectedEffect = "生成 receipt.html，上方显示合并表头发货表格，下方衔接独立排版的签收栏。",
                DefaultFileName = "receipt.html",
                SourceResourceName = "Examples.OrderTable.cs",
                SourceFileDisplayName = "Examples/Components/OrderTable.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "orderTitle",
                        DisplayName = "表格合并表头文字",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "发货单",
                        Description = "表格首行跨两列合并单元格的标题文案。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "quantity",
                        DisplayName = "发货件数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "示例行“笔记本”的发货数量（1～9999）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string title = ExampleParameterReader.GetString(args, "orderTitle", "发货单");
                    int qty = ExampleParameterReader.GetInt(args, "quantity", 2, 1, 9999);
                    byte[] bytes = await OrderTable.BuildOrderWithReceiptAsync(title, qty, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成合并表头与内联子报表 HTML（表头“{title}”，件数={qty}）。",
                        "receipt.html",
                        bytes);
                }
            },

            // ==================== 排版、分页与断打 ====================
            new ExampleDescriptor
            {
                Id = "layout-prepared-snapshot",
                Category = ExampleCategory.Layout,
                Title = "保存并离线重开 FPX 准备快照",
                ApiSignature = "report.SavePreparedAsync(stream, FpxWriteOptions) → archive.LoadPreparedAsync(stream)",
                Summary = "将已排版的页面保存为压缩 FPX 快照流，交由全新 Report 实例脱离模板与数据库直接导出 PDF。",
                ExpectedEffect = "生成 snapshot.pdf，证明接收端无需原始模板、数据源或脚本即可还原归档页面。",
                DefaultFileName = "snapshot.pdf",
                SourceResourceName = "Examples.PreparedSnapshot.cs",
                SourceFileDisplayName = "Examples/Layout/PreparedSnapshot.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "归档单据标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "已归档发货单",
                        Description = "写入原始准备快照的报表标题。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "compress",
                        DisplayName = "启用 Gzip 压缩",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "控制 FpxWriteOptions.Compress，开启后自动以 Gzip 压缩快照流。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string caption = ExampleParameterReader.GetString(args, "caption", "已归档发货单");
                    bool compress = ExampleParameterReader.GetBool(args, "compress", true);
                    byte[] bytes = await PreparedSnapshot.ReopenCompressedPagesAsync(caption, compress, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已完成 FPX 快照保存（压缩={compress}）、离线重开并导出 PDF（{bytes.Length:N0} 字节）。",
                        "snapshot.pdf",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-page-limit-png",
                Category = ExampleCategory.Layout,
                Title = "限制排版页数并生成首屏 PNG 缩略图",
                ApiSignature = "await report.PrepareAsync(pagesLimit: 1) → report.RenderPageAsync(layout, 0)",
                Summary = "绑定大批量明细行，但通过 pagesLimit 提前停止分页，只把第 1 页渲染为 PNG 图像用于快速首屏预览。",
                ExpectedEffect = "生成 first-page.png 首页位图，适合大数据报表列表缩略图或快速预览。",
                DefaultFileName = "first-page.png",
                SourceResourceName = "Examples.PagePreview.cs",
                SourceFileDisplayName = "Examples/Layout/PagePreview.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "totalRows",
                        DisplayName = "明细总行数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "100",
                        Description = "模拟传入的商品数据总条数（1～500）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "pageLimit",
                        DisplayName = "最大准备页数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "1",
                        Description = "传给 PrepareAsync(pagesLimit) 的正整数上限（1～20）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int totalRows = ExampleParameterReader.GetInt(args, "totalRows", 100, 1, 500);
                    int pageLimit = ExampleParameterReader.GetInt(args, "pageLimit", 1, 1, 20);
                    byte[] bytes = await PagePreview.RenderFirstPageAsync(totalRows, pageLimit, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已从 {totalRows} 条明细中限制准备 {pageLimit} 页，并渲染首页 PNG（{bytes.Length:N0} 字节）。",
                        "first-page.png",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-refresh-append",
                Category = ExampleCategory.Layout,
                Title = "刷新页面并追加合并多张单据",
                ApiSignature = "await report.RefreshAsync() → await report.PrepareAsync(append: true)",
                Summary = "先用最新数据覆盖旧排版（RefreshAsync），再用 append: true 将第二张单据追加合并至同一份准备快照。",
                ExpectedEffect = "生成两页的 combined.pdf：第 1 页为更正后的第一单，第 2 页为追加的第二单。",
                DefaultFileName = "combined.pdf",
                SourceResourceName = "Examples.PageRefresh.cs",
                SourceFileDisplayName = "Examples/Layout/PageRefresh.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "firstOrderCaption",
                        DisplayName = "第一单标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "第一单 · 已更正",
                        Description = "调用 RefreshAsync 覆盖第一页时使用的标题。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "secondOrderCaption",
                        DisplayName = "第二单标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "第二单 · 合并追加",
                        Description = "调用 PrepareAsync(append: true) 追加第二页时使用的标题。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string first = ExampleParameterReader.GetString(args, "firstOrderCaption", "第一单 · 已更正");
                    string second = ExampleParameterReader.GetString(args, "secondOrderCaption", "第二单 · 合并追加");
                    byte[] bytes = await PageRefresh.RefreshAndAppendPagesAsync(first, second, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已刷新首单并追加第二单，导出合并 PDF（{bytes.Length:N0} 字节）。",
                        "combined.pdf",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-grouped-subtotals",
                Category = ExampleCategory.Layout,
                Title = "过滤、排序、分组小计与条件高亮",
                ApiSignature = "GroupHeader + GroupFooter + ReportTotal(ResetAfterPrint = true) + ConditionalFormats",
                Summary = "剔除退单记录，按商品排序分组、组尾自动计算小计并清零，同时对高金额行应用条件底色高亮。",
                ExpectedEffect = "生成 groups.html：笔记本小计 45、签字笔小计 12，达到阈值的金额行显示暖黄色高亮。",
                DefaultFileName = "groups.html",
                SourceResourceName = "Examples.GroupedSales.cs",
                SourceFileDisplayName = "Examples/Layout/GroupedSales.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "highlightThreshold",
                        DisplayName = "金额高亮阈值（元）",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "30",
                        Description = "单行金额 >= 该值时触发 ConditionalFormatRule 暖黄色背景。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    decimal threshold = ExampleParameterReader.GetDecimal(args, "highlightThreshold", 30m, 0m, 100000m);
                    byte[] bytes = await GroupedSales.CalculateProductSubtotalsAsync(threshold, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已完成分组小计排版（高亮阈值 >= {threshold} 元）。",
                        "groups.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-watermark-bookmarks",
                Category = ExampleCategory.Layout,
                Title = "双遍总页数、水印、镜像边距与 PDF 书签",
                ApiSignature = "Document.DoublePass = true + ReportWatermark + Bookmark / OutlineExpression",
                Summary = "开启双遍渲染计算准确总页数，为页面配置文字水印、装订镜像边距及 PDF 原生书签大纲树。",
                ExpectedEffect = "生成 bookmarks.pdf，在 PDF 阅读器侧边目录可点击“上海门店”“杭州门店”快速跳转。",
                DefaultFileName = "bookmarks.pdf",
                SourceResourceName = "Examples.PageNavigation.cs",
                SourceFileDisplayName = "Examples/Layout/PageNavigation.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "watermarkText",
                        DisplayName = "水印文字",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "SAMPLE",
                        Description = "倾斜绘制在每页背景上的水印文案。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "enableWatermark",
                        DisplayName = "启用水印",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "是否开启 ReportWatermark.Enabled。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string watermark = ExampleParameterReader.GetString(args, "watermarkText", "SAMPLE");
                    bool enabled = ExampleParameterReader.GetBool(args, "enableWatermark", true);
                    byte[] bytes = await PageNavigation.AddBookmarksAndWatermarkAsync(watermark, enabled, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成带 PDF 目录书签与双遍页脚的 PDF（水印={(enabled ? watermark : "关闭")}，{bytes.Length:N0} 字节）。",
                        "bookmarks.pdf",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-abort-retry",
                Category = ExampleCategory.Layout,
                Title = "拦截异常数据主动 Abort 并重排",
                ApiSignature = "report.Abort() + catch (OperationCanceledException) when (report.Aborted)",
                Summary = "在数据投影阶段检测到非法负数量时立即调用 report.Abort() 停止排版，修正数据后安全重新生成。",
                ExpectedEffect = "生成 retry.html，内容为修正后的合法单据，避免异常数据流出半张错单。",
                DefaultFileName = "retry.html",
                SourceResourceName = "Examples.CancelledOrder.cs",
                SourceFileDisplayName = "Examples/Layout/CancelledOrder.cs",
                Parameters = [],
                ExecuteAsync = async (_, token) =>
                {
                    byte[] bytes = await CancelledOrder.AbortInvalidOrderAsync(token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        "已验证负数触发 Abort() 中止，并成功使用修正数据重排 HTML。",
                        "retry.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-repeated-headers",
                Category = ExampleCategory.Layout,
                Title = "跨页重复表头、命名样式与页尾回跳",
                ApiSignature = "PageHeader + ReportStyle + ReportHyperlink(Bookmark)",
                Summary = "传入长明细自动跨页，每页顶部重复列标题，统一应用命名样式，并在页脚提供点击跳回标题的书签链接。",
                ExpectedEffect = "生成多页 multipage.html，每页均含列标题与“第 X / Y 页 · 回到标题”可点击链接。",
                DefaultFileName = "multipage.html",
                SourceResourceName = "Examples.RepeatedHeaders.cs",
                SourceFileDisplayName = "Examples/Layout/RepeatedHeaders.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "rowCount",
                        DisplayName = "明细行数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "48",
                        Description = "生成的订单明细总行数（10～200，默认 48 行自动分多页）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int rows = ExampleParameterReader.GetInt(args, "rowCount", 48, 10, 200);
                    byte[] bytes = await RepeatedHeaders.PaginateLongOrderAsync(rows, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成 {rows} 条明细的跨页重复表头 HTML。",
                        "multipage.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "layout-continuation-print",
                Category = ExampleCategory.Layout,
                Title = "旧纸断打 / 续打（跳过已印行与上方保护）",
                ApiSignature = "await report.PrepareContinuationAsync(new PrintContinuation { SkipRows, StartRow, ... })",
                Summary = "在已打印过前 N 行的旧纸上接续打印新增明细：扣除已印记录，按纸面行号计算毫米起点，并确保起印线上方无墨。",
                ExpectedEffect = "生成 continuation-page.png 首张续打页预览图，上方已印区域留白保护，剩余明细从指定行号开始输出。",
                DefaultFileName = "continuation-page.png",
                SourceResourceName = "Examples.ContinuationPrint.cs",
                SourceFileDisplayName = "Examples/Layout/ContinuationPrint.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "totalRows",
                        DisplayName = "全量明细总数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "20",
                        Description = "本次传入的全部明细记录条数（必须大于已印条数）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "skipRows",
                        DisplayName = "已印跳过的条数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "8",
                        Description = "需要跳过的主记录数；若仅传入增量新记录则填 0。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "startRow",
                        DisplayName = "纸面起印行号",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "9",
                        Description = "旧纸上本次开始落墨的行号（从 1 开始计数）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "topMillimeters",
                        DisplayName = "首行距纸顶（mm）",
                        TypeName = "double",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "42",
                        Description = "第 1 行明细距离纸张顶边的物理毫米数（已含上边距）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "rowHeightMillimeters",
                        DisplayName = "纸面行距（mm）",
                        TypeName = "double",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "12",
                        Description = "纸面相邻两行的物理间距（仅用于定位起印位置）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int total = ExampleParameterReader.GetInt(args, "totalRows", 20, 2, 200);
                    int skip = ExampleParameterReader.GetInt(args, "skipRows", 8, 0, total - 1);
                    int startRow = ExampleParameterReader.GetInt(args, "startRow", 9, 1, 20);
                    double topMm = ExampleParameterReader.GetDouble(args, "topMillimeters", 42, 0, 200);
                    double rowMm = ExampleParameterReader.GetDouble(args, "rowHeightMillimeters", 12, 1, 50);

                    byte[] bytes = await ContinuationPrint
                        .RenderContinuationPageAsync(total, skip, startRow, topMm, rowMm, token)
                        .ConfigureAwait(false);

                    double startPosition = topMm + (startRow - 1) * rowMm;
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成旧纸断打首张纸 PNG（跳过 {skip} 条，从第 {startRow} 行 / 距纸顶 {startPosition:0.##} mm 起印，{bytes.Length:N0} 字节）。",
                        "continuation-page.png",
                        bytes);
                }
            },

            // ==================== 脚本与表达式诊断 ====================
            new ExampleDescriptor
            {
                Id = "scripting-events-discount",
                Category = ExampleCategory.Scripting,
                Title = "StartReport 事件与 C# 脚本计算折扣",
                ApiSignature = "report.AllowScriptExecution = true + report.StartReport + report.InvokeMethod(...)",
                Summary = "在受控模板中注入 C# 折扣函数，结合 StartReport 生命周期事件与组件表达式动态计算折后实付金额。",
                ExpectedEffect = "生成 discount.html：标题显示 100 元折后试算，明细金额列自动按折扣系数重新计算。",
                DefaultFileName = "discount.html",
                SourceResourceName = "Examples.OrderEvents.cs",
                SourceFileDisplayName = "Examples/Scripting/OrderEvents.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "discountRate",
                        DisplayName = "折扣系数",
                        TypeName = "decimal",
                        Kind = ExampleParameterKind.Decimal,
                        DefaultValue = "0.8",
                        Description = "小数折扣比例（0.1～1.0），例如 0.8 表示八折、0.85 表示八五折。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    decimal rate = ExampleParameterReader.GetDecimal(args, "discountRate", 0.8m, 0.1m, 1.0m);
                    byte[] bytes = await OrderEvents.CalculateDiscountAsync(rate, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已执行可信 C# 脚本并按 {rate * 10:0.#} 折计算金额。",
                        "discount.html",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "scripting-expression-diagnosis",
                Category = ExampleCategory.Scripting,
                Title = "精准定位错误表达式的组件与路径",
                ApiSignature = "catch (ReportExpressionException) → report.LastPreparationDiagnostic",
                Summary = "演示模板中存在非法表达式时，如何安全捕获诊断对象并提取出错组件名称与模板路径（不泄露业务数据）。",
                ExpectedEffect = "返回 diagnosis.txt 诊断文本，清晰列出错误说明、组件名（Amount）及模板层级路径。",
                DefaultFileName = "diagnosis.txt",
                SourceResourceName = "Examples.ExpressionDiagnosis.cs",
                SourceFileDisplayName = "Examples/Scripting/ExpressionDiagnosis.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "invalidExpression",
                        DisplayName = "测试错误表达式",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "1 + * 2",
                        Description = "故意传入语法错误的表达式，用于触发并观察精准诊断路径。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string expression = ExampleParameterReader.GetString(args, "invalidExpression", "1 + * 2");
                    byte[] bytes = await ExpressionDiagnosis.LocateInvalidExpressionAsync(expression, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        "已捕获表达式语法异常并提取精准定位诊断。",
                        "diagnosis.txt",
                        bytes);
                }
            },

            // ==================== 导出与安全选项 ====================
            new ExampleDescriptor
            {
                Id = "export-sales-formats",
                Category = ExampleCategory.Export,
                Title = "导出销售发货单（支持全部 31 种格式）",
                ApiSignature = "await report.PrepareAsync() → await report.ExportAsync(RenderFormat format, stream)",
                Summary = "一套标准导出流程支持 PDF、HTML、XLSX、DOCX、ODS、PPTX、PNG、SVG、CSV、ZPL 等全部 31 种 RenderFormat。",
                ExpectedEffect = "生成 sales.<格式> 文件字节；HTML 可直接在线预览，其他格式可直接下载或打开验证。",
                DefaultFileName = "sales.pdf",
                SourceResourceName = "Examples.SalesExport.cs",
                SourceFileDisplayName = "Examples/Export/SalesExport.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "format",
                        DisplayName = "输出文件格式",
                        TypeName = "RenderFormat",
                        Kind = ExampleParameterKind.Choice,
                        DefaultValue = nameof(RenderFormat.Pdf),
                        AllowedValues = AllRenderFormats,
                        Description = "从全部 31 种 RenderFormat 中任选一种，例如 Pdf、Html、Xlsx、Docx、Png、Svg、Ods、Pptx、Zpl。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "caption",
                        DisplayName = "发货单标题",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "销售发货单 · 上海门店",
                        Description = "设置到模板 Parameters.Caption 的单据主标题。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    RenderFormat format = ExampleParameterReader.GetEnum(args, "format", RenderFormat.Pdf);
                    string caption = ExampleParameterReader.GetString(args, "caption", "销售发货单 · 上海门店");
                    byte[] bytes = await SalesExport.ExportSalesAsync(format, caption, token).ConfigureAwait(false);
                    string fileName = $"sales.{format.ToString().ToLowerInvariant()}";
                    return ExampleExecutionResult.FromFileBytes(
                        $"已导出 {format} 格式文件 {fileName}（{bytes.Length:N0} 字节）。",
                        fileName,
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "export-xlsx-options",
                Category = ExampleCategory.Export,
                Title = "Excel 冻结窗格、页签色与打印缩放",
                ApiSignature = "await report.RenderPreparedAsync(RenderFormat.Xlsx, new XlsxExportOptions { ... })",
                Summary = "导出 15 行库存盘点表到 Excel，配置顶部冻结行、左侧冻结列、底部工作表页签色以及“调整为一页宽”。",
                ExpectedEffect = "生成 frozen.xlsx，使用 Excel 或 LibreOffice Calc 打开后表头自动冻结且页签呈自定义配色。",
                DefaultFileName = "frozen.xlsx",
                SourceResourceName = "Examples.WorkbookOptions.cs",
                SourceFileDisplayName = "Examples/Export/WorkbookOptions.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "frozenRowCount",
                        DisplayName = "冻结顶部行数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "3",
                        Description = "按导出后的 Excel 网格计算冻结顶部行数（0～20）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "frozenColumnCount",
                        DisplayName = "冻结左侧列数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "冻结左侧列数（0～10）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "tabColorHex",
                        DisplayName = "页签颜色",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "#14758A",
                        Description = "工作表底部标签的十六进制 RGB 颜色。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "fitToPage",
                        DisplayName = "按页宽缩放打印",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "是否在 Excel 页面设置中启用 FitToPage。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    int rows = ExampleParameterReader.GetInt(args, "frozenRowCount", 3, 0, 20);
                    int cols = ExampleParameterReader.GetInt(args, "frozenColumnCount", 2, 0, 10);
                    string tabColor = ExampleParameterReader.GetString(args, "tabColorHex", "#14758A");
                    bool fit = ExampleParameterReader.GetBool(args, "fitToPage", true);
                    byte[] bytes = await WorkbookOptions.FreezeWorksheetHeadersAsync(rows, cols, tabColor, fit, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已导出 Excel 工作簿 frozen.xlsx（冻结 {rows} 行 {cols} 列，页签色 {tabColor}，{bytes.Length:N0} 字节）。",
                        "frozen.xlsx",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "export-pdf-password",
                Category = ExampleCategory.Export,
                Title = "带打开密码与权限控制的加密 PDF",
                ApiSignature = "await report.RenderPreparedAsync(RenderFormat.Pdf, new PdfExportOptions { UserPassword, ... })",
                Summary = "导出受密码保护的 PDF 文档，分别指定用户打开口令、所有者口令以及是否允许阅读器打印。",
                ExpectedEffect = "生成 protected.pdf，打开时需要输入指定的用户密码（默认 demo）。",
                DefaultFileName = "protected.pdf",
                SourceResourceName = "Examples.PdfAccess.cs",
                SourceFileDisplayName = "Examples/Export/PdfAccess.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "userPassword",
                        DisplayName = "PDF 打开密码",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "demo",
                        Description = "阅读器打开此 PDF 时要求输入的密码（仅演示用途）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "ownerPassword",
                        DisplayName = "所有者管理密码",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "demo-owner",
                        Description = "修改权限时使用的管理密码。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "allowPrint",
                        DisplayName = "允许打印",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "是否在 PDF 权限位中授予 PdfPermissions.AllowPrint。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string userPwd = ExampleParameterReader.GetString(args, "userPassword", "demo");
                    string ownerPwd = ExampleParameterReader.GetString(args, "ownerPassword", "demo-owner");
                    bool allowPrint = ExampleParameterReader.GetBool(args, "allowPrint", true);
                    byte[] bytes = await PdfAccess.ExportPasswordProtectedPdfAsync(userPwd, ownerPwd, allowPrint, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已生成加密 PDF（打开密码：{userPwd}，允许打印={allowPrint}，{bytes.Length:N0} 字节）。",
                        "protected.pdf",
                        bytes);
                }
            },

            // ==================== 打印演练与传输 ====================
            new ExampleDescriptor
            {
                Id = "delivery-print-rehearsal",
                Category = ExampleCategory.Delivery,
                Title = "离线打印参数校验与演练（不出纸）",
                ApiSignature = "PrintPageRange.Validate(range, pageCount) → report.PrintPreparedAsync(options)",
                Summary = "在显式禁用物理设备发现与系统打印的演练服务下，验证页码范围语法、打印份数和双面设置。",
                ExpectedEffect = "返回 print-check.txt 校验回执；不会枚举本机打印机，也不会真正向设备出纸。",
                DefaultFileName = "print-check.txt",
                SourceResourceName = "Examples.PrintRehearsal.cs",
                SourceFileDisplayName = "Examples/Export/PrintRehearsal.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "pageRange",
                        DisplayName = "页码范围",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "1",
                        Description = "从 1 开始的页码范围（本示例共 1 页，可填 1 或 1-1；填 2 可观察越界报错）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "copies",
                        DisplayName = "打印份数",
                        TypeName = "int",
                        Kind = ExampleParameterKind.Integer,
                        DefaultValue = "2",
                        Description = "提交给 PrintOptions.Copies 的份数（1～99）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "duplex",
                        DisplayName = "双面打印",
                        TypeName = "bool",
                        Kind = ExampleParameterKind.Boolean,
                        DefaultValue = "true",
                        Description = "是否开启 PrintOptions.Duplex。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string range = ExampleParameterReader.GetString(args, "pageRange", "1");
                    int copies = ExampleParameterReader.GetInt(args, "copies", 2, 1, 99);
                    bool duplex = ExampleParameterReader.GetBool(args, "duplex", true);
                    byte[] bytes = await PrintRehearsal.ValidatePrintSettingsAsync(range, copies, duplex, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        $"已完成离线打印参数校验（页码={range}，份数={copies}，未触碰物理设备）。",
                        "print-check.txt",
                        bytes);
                }
            },
            new ExampleDescriptor
            {
                Id = "delivery-transports",
                Category = ExampleCategory.Delivery,
                Title = "文件、邮件与 Webhook 三种传输管线",
                ApiSignature = "FileSystemReportTransport / EmailReportTransport / WebhookReportTransport",
                Summary = "将同一份 PDF 依次交给文件系统（临时目录验证后清理）、离线邮件回调与离线 Webhook 回调管线投递。",
                ExpectedEffect = "返回 delivery.txt 投递日志，展示三种 IReportTransport 实现的调用参数与回执结果。",
                DefaultFileName = "delivery.txt",
                SourceResourceName = "Examples.OfflineDelivery.cs",
                SourceFileDisplayName = "Examples/Export/OfflineDelivery.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "recipient",
                        DisplayName = "模拟收件邮箱",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "demo@example.invalid",
                        Description = "传给模拟邮件传输器的收件人地址（纯本地回调，不发送真实外网邮件）。"
                    },
                    new ExampleParameterSpec
                    {
                        Name = "attachmentFileName",
                        DisplayName = "附件/目标文件名",
                        TypeName = "string",
                        Kind = ExampleParameterKind.Text,
                        DefaultValue = "order.pdf",
                        Description = "落盘及邮件附件使用的文件名（不含目录路径）。"
                    }
                ],
                ExecuteAsync = async (args, token) =>
                {
                    string recipient = ExampleParameterReader.GetString(args, "recipient", "demo@example.invalid");
                    string fileName = Path.GetFileName(ExampleParameterReader.GetString(args, "attachmentFileName", "order.pdf"));
                    byte[] bytes = await OfflineDelivery.InspectDeliveryAsync(recipient, fileName, token).ConfigureAwait(false);
                    return ExampleExecutionResult.FromFileBytes(
                        "已完成文件、邮件与 Webhook 三种离线传输管线演练。",
                        "delivery.txt",
                        bytes);
                }
            }
        ];
    }

    /// <summary>
    /// 构建命令行批量运行目录：保留全部非通用导出示例，并将 31 种 <see cref="RenderFormat"/> 逐一展开为独立文件任务。
    /// </summary>
    /// <returns>完整命令行离线示例集合（55 项以上）。</returns>
    private static IReadOnlyList<ExampleDescriptor> BuildCliExamples()
    {
        var items = new List<ExampleDescriptor>();
        foreach (ExampleDescriptor example in CoreExamples)
        {
            if (example.Id == "export-sales-formats")
            {
                continue;
            }

            items.Add(example);
        }

        foreach (RenderFormat format in Enum.GetValues<RenderFormat>())
        {
            string formatUpper = format.ToString().ToUpperInvariant();
            string fileName = $"sales.{format.ToString().ToLowerInvariant()}";

            items.Add(new ExampleDescriptor
            {
                Id = $"export-sales-{format.ToString().ToLowerInvariant()}",
                Category = ExampleCategory.Export,
                Title = $"导出销售发货单（{formatUpper}）",
                ApiSignature = $"await report.ExportAsync(RenderFormat.{format}, outputStream, token)",
                Summary = $"使用同一套销售发货单代码导出 {formatUpper} 格式文件。",
                ExpectedEffect = $"在本次独立输出目录中生成 {fileName}。",
                DefaultFileName = fileName,
                SourceResourceName = "Examples.SalesExport.cs",
                SourceFileDisplayName = "Examples/Export/SalesExport.cs",
                Parameters =
                [
                    new ExampleParameterSpec
                    {
                        Name = "format",
                        DisplayName = "输出格式",
                        TypeName = "RenderFormat",
                        Kind = ExampleParameterKind.Choice,
                        DefaultValue = format.ToString(),
                        AllowedValues = [format.ToString()],
                        Description = $"固定演示 RenderFormat.{format} 导出。"
                    }
                ],
                ExecuteAsync = async (_, token) =>
                {
                    byte[] bytes = await SalesExport
                        .ExportSalesAsync(format, "销售发货单 · 上海门店", token)
                        .ConfigureAwait(false);

                    return ExampleExecutionResult.FromFileBytes(
                        $"已导出 {formatUpper} 文件 {fileName}（{bytes.Length:N0} 字节）。",
                        fileName,
                        bytes);
                }
            });
        }

        return items;
    }
}

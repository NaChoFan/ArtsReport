using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>
/// 表示报表页面中的一个报表带，用于承载文本、图片、表格等报表组件。
/// </summary>
public sealed class ReportBand
{
    /// <summary>获取或设置带背景的内嵌纹理，随每次打印独立从带原点开始平铺。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReportTextureFill? TextureFill { get; set; }

    /// <summary>
    /// 获取或设置报表带唯一标识。
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 获取或设置报表带名称。
    /// </summary>
    public string Name { get; set; } = "Band1";

    /// <summary>
    /// 获取或设置报表带类型。
    /// </summary>
    public ReportBandKind Kind { get; set; } = ReportBandKind.Data;

    /// <summary>获取或设置报表带的初始可见性。隐藏带不占纸面，逐页显示规则只在本次布局中覆盖初值。</summary>
    public bool Visible { get; set; } = true;

    /// <summary>获取或设置页眉、页脚及所属子带的奇偶页限制。父带与子带可分别选择显示页。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ReportPageParity PageParity { get; set; }

    /// <summary>获取或设置原生带打印前的事件名。仅保存订阅关系，不能据此授权执行模板代码。</summary>
    public string BeforePrintEvent { get; set; } = string.Empty;

    /// <summary>
    /// 获取或设置报表带高度，单位为毫米。
    /// </summary>
    public double Height { get; set; } = 20;

    /// <summary>获取或设置报表带的背景色。未设置时保留透明底色，填充范围随实际排版高度变化。</summary>
    public string? Background { get; set; }

    /// <summary>获取或设置数据带偶数行的命名样式。只应用背景填充，不改变带中各组件的字体和边线。</summary>
    public string? EvenStyleName { get; set; }

    /// <summary>获取或设置报表带需要绘制的外框边，默认不绘制任何边。</summary>
    public ReportBorderLines BorderLines { get; set; }

    /// <summary>获取或设置报表带外框的线条颜色。</summary>
    public string BorderColor { get; set; } = "#000000";

    /// <summary>获取或设置报表带外框的线条宽度，单位为 96 DPI 下的像素，不参与内容区域计算。</summary>
    public double BorderWidth { get; set; } = 1;

    /// <summary>获取或设置报表带外框的线条样式，默认使用连续实线。</summary>
    public ReportBorderStyle BorderStyle { get; set; }

    /// <summary>
    /// 获取或设置绑定的数据源名称。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>
    /// 获取或设置主数据带名称；为空表示顶级 DataBand，填写后本带在每条主记录之后展开。
    /// </summary>
    public string? ParentBandName { get; set; }

    /// <summary>
    /// 获取或设置嵌套数据带使用的 Dictionary 关系名称；为空时按主从数据源自动匹配。指定关系失效或匹配关系全部禁用时不输出真实明细。
    /// </summary>
    public string? RelationName { get; set; }

    /// <summary>
    /// 获取或设置主数据带关联字段表达式，例如 Id 或 [Fields.Id]。显式键须两侧同时配置；字段缺失不参与匹配。
    /// </summary>
    public string? ParentKeyExpression { get; set; }

    /// <summary>
    /// 获取或设置当前从数据带关联字段表达式，例如 OrderId 或 [Fields.OrderId]。
    /// </summary>
    public string? DetailKeyExpression { get; set; }

    /// <summary>
    /// 获取或设置数据带排序字段表达式，例如 Name 或 [Fields.Name]；为空时保持数据源顺序。
    /// </summary>
    public string? SortExpression { get; set; }

    /// <summary>
    /// 获取或设置数据带排序方向。
    /// </summary>
    public ReportSortDirection SortDirection { get; set; }

    /// <summary>
    /// 获取或设置多字段排序规则，按集合顺序依次应用；集合为空时兼容使用 SortExpression 和 SortDirection。
    /// </summary>
    public List<ReportSortDefinition> Sorts { get; set; } = [];

    /// <summary>
    /// 获取或设置数据带过滤表达式，支持 ==、!=、&gt;、&gt;=、&lt;、&lt;=，例如 [Fields.Amount] &gt;= 100。
    /// </summary>
    public string? FilterExpression { get; set; }
    /// <summary>
    /// 获取或设置数据带最多输出的记录数；0 表示不限制。限制在过滤和排序之后应用。
    /// </summary>
    public int MaxRows { get; set; }

    /// <summary>
    /// 获取或设置未绑定数据源时虚拟数据带重复输出的行数；0 表示使用默认单次设计输出。
    /// </summary>
    public int RowCount { get; set; }

    /// <summary>
    /// 获取或设置数据源没有记录时是否仍输出一次数据带，以便显示空状态或固定内容。
    /// </summary>
    public bool PrintIfDataSourceEmpty { get; set; }

    /// <summary>获取或设置子带是否仅在其所属数据带没有有效记录时输出一次，供空结果提示使用。</summary>
    public bool PrintIfDataBandEmpty { get; set; }

    /// <summary>子带一次允许补齐的最大目标行数，防止异常模板通过空记录扩张生成无界计划。</summary>
    public const int MaximumCompletionRows = 10_000;

    /// <summary>获取或设置子带补齐父数据带的目标行数。零表示普通子带，正值仅补足缺少的行，不改变真实记录或汇总。</summary>
    public int CompleteToNRows { get; set; }

    /// <summary>获取或设置同表层级列表的唯一键，例如 Employees.EmployeeID。须与父键列一起配置。</summary>
    public string? IdColumn { get; set; }

    /// <summary>获取或设置同表层级列表的父键，例如 Employees.ReportsTo。空值或筛选后不在结果内的父记录表示当前分支从根开始。</summary>
    public string? ParentIdColumn { get; set; }

    /// <summary>获取或设置层级列表每深入一级增加的横向缩进，单位为毫米。根节点的缩进始终为零。</summary>
    public double Indent { get; set; }

    /// <summary>
    /// 获取或设置是否尽量让当前 DataBand 记录及其全部递归明细带保持在同一页；整块高于单页正文时允许自然拆页。
    /// </summary>
    public bool KeepDetail { get; set; }

    /// <summary>获取或设置 DataBand 的分栏数；1 表示不分栏。</summary>
    public int ColumnCount { get; set; } = 1;

    /// <summary>获取或设置单栏宽度，单位为毫米；0 表示按页面内容宽度和栏数自动计算。</summary>
    public double ColumnWidth { get; set; }

    /// <summary>获取或设置多栏记录的填充顺序。</summary>
    public DataBandColumnLayout ColumnLayout { get; set; }

    /// <summary>获取或设置分组字段表达式，例如 Name 或 [Fields.Name]。</summary>
    public string? GroupExpression { get; set; }

    /// <summary>获取或设置当前带在预览大纲中的标题表达式。以每次输出时的业务行求值。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OutlineExpression { get; set; }

    /// <summary>获取或设置分组头按分组表达式排序的方向。普通新建报表默认保留既有行序，FRX 缺省的分组头按升序导入。</summary>
    public ReportSortDirection GroupSortOrder { get; set; } = ReportSortDirection.None;

    /// <summary>
    /// 获取或设置分组尾所属的分组头名称。
    /// 该属性仅对 <see cref="ReportBandKind.GroupFooter"/> 生效；为空时按 Band 顺序兼容旧模板。
    /// </summary>
    public string? GroupHeaderName { get; set; }

    /// <summary>获取或设置是否尽量让本报表带与紧随内容保持在同一页。</summary>
    public bool KeepTogether { get; set; }

    /// <summary>
    /// 获取或设置组头或组尾是否至少与一条数据记录保持同页，避免分页后出现悬空标题或汇总。
    /// </summary>
    public bool KeepWithData { get; set; }

    /// <summary>
    /// 获取或设置分组内容跨页时是否在新页重复输出本分组头。
    /// 该属性仅对 <see cref="ReportBandKind.GroupHeader"/> 生效。
    /// </summary>
    public bool RepeatOnEveryPage { get; set; }

    /// <summary>
    /// 获取或设置从第二个分组开始，是否在输出本分组头前强制换页。
    /// 该属性仅对 <see cref="ReportBandKind.GroupHeader"/> 生效，首个分组不会产生空白页。
    /// </summary>
    public bool StartNewPage { get; set; }

    /// <summary>
    /// 获取或设置当前 GroupHeader 或 DataBand 开始输出时是否把逻辑页码重置为 1；通常与 StartNewPage 配合使用。
    /// </summary>
    public bool ResetPageNumber { get; set; }

    /// <summary>
    /// 获取或设置是否把当前 Band 贴靠页面正文区底部输出；正文空间不足时先换页，并自动避开 PageFooter。
    /// </summary>
    public bool PrintOnBottom { get; set; }

    /// <summary>
    /// 获取或设置当前 Band 在页面剩余空间不足时是否允许拆成多个分页段；组件是否可拆仍由组件自身 CanBreak 决定。
    /// </summary>
    public bool CanBreak { get; set; }

    /// <summary>
    /// 获取或设置正文带是否可按当前记录的可见组件底边收缩高度。默认关闭，保留模板设计高度作为最小值。
    /// </summary>
    public bool CanShrink { get; set; }

    /// <summary>
    /// 获取或设置报表带中的组件集合。
    /// </summary>
    [XmlArrayItem("TextObject", typeof(TextObject))]
    [XmlArrayItem("ZipCodeObject", typeof(ZipCodeObject))]

    [XmlArrayItem("PictureObject", typeof(PictureObject))]
    [XmlArrayItem("TableObject", typeof(TableObject))]
    [XmlArrayItem("MatrixObject", typeof(MatrixObject))]
    [XmlArrayItem("BarcodeObject", typeof(BarcodeObject))]
    [XmlArrayItem("MapObject", typeof(MapObject))]
    [XmlArrayItem("DigitalSignatureObject", typeof(DigitalSignatureObject))]
    [XmlArrayItem("ChartObject", typeof(ChartObject))]
    [XmlArrayItem("SubreportObject", typeof(SubreportObject))]
    [XmlArrayItem("GaugeObject", typeof(GaugeObject))]
    [XmlArrayItem("RFIDLabel", typeof(RFIDLabel))]
    [XmlArrayItem("ShapeObject", typeof(ShapeObject))]
    [XmlArrayItem("LineObject", typeof(LineObject))]
    [XmlArrayItem("CheckBoxObject", typeof(CheckBoxObject))]
    [XmlArrayItem("RichTextObject", typeof(RichTextObject))]
    [XmlArrayItem("ContainerObject", typeof(ContainerObject))]
    public List<ReportComponent> Components { get; set; } = [];

    /// <summary>
    /// 获取供 JSON 多态序列化使用的组件集合。
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<ReportComponent> ComponentView => Components;
}

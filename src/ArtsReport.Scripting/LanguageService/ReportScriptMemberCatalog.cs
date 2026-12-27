using ArtsReport.Core;

namespace ArtsReport.Scripting.LanguageService;

/// <summary>
/// 集中维护报表宿主、报表对象与常用 .NET 类型的脚本成员元数据，供本地补全与悬浮提示共用。
/// </summary>
internal static class ReportScriptMemberCatalog
{
    internal sealed record MemberDescriptor(
        string Name,
        string InsertText,
        string Kind,
        string Detail,
        string Documentation,
        string ReturnType,
        int Boost = 0,
        int CursorOffsetDelta = 0,
        bool TriggerNextCompletion = false);

    private static readonly IReadOnlyList<MemberDescriptor> CommonComponentMembers =
    [
        new("Visible", "Visible", "property", "bool", "获取或设置组件在输出时是否可见。", "bool", 20),
        new("Name", "Name", "property", "string", "获取组件的唯一名称。", "string", 10),
        new("Left", "Left", "property", "float", "获取或设置组件左边缘位置。", "double", 5),
        new("Top", "Top", "property", "float", "获取或设置组件上边缘位置。", "double", 5),
        new("Width", "Width", "property", "float", "获取或设置组件宽度。", "double", 5),
        new("Height", "Height", "property", "float", "获取或设置组件高度。", "double", 5),
        new("Printable", "Printable", "property", "bool", "获取或设置组件是否允许打印。", "bool", 4),
        new("Exportable", "Exportable", "property", "bool", "获取或设置组件是否允许导出。", "bool", 4),
        new("TextColor", "TextColor", "property", "Color", "获取或设置前景文字颜色。", "Color", 8),
        new("FillColor", "FillColor", "property", "Color", "获取或设置背景填充颜色。", "Color", 6),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> ReportHostMembers =
    [
        new("GetColumnValue", "GetColumnValue(\"\")", "method", "object? GetColumnValue(string complexName)", "按“数据源.字段”读取当前活动行值；输入引号内可自动补全可用字段。", "object", 40, -2, true),
        new("GetColumnValueNullable", "GetColumnValueNullable(\"\")", "method", "object? GetColumnValueNullable(string complexName)", "按“数据源.字段”读取当前活动行值并保留空值。", "object", 30, -2, true),
        new("GetParameterValue", "GetParameterValue(\"\")", "method", "object? GetParameterValue(string name)", "读取指定名称的报表参数值，缺失时返回 null。", "object", 28, -2, true),
        new("SetParameterValue", "SetParameterValue(\"\", )", "method", "void SetParameterValue(string name, object? value)", "设置本次运行的报表参数值，不修改模板默认值。", "void", 24, -4, true),
        new("GetVariableValue", "GetVariableValue(\"\")", "method", "object? GetVariableValue(string name)", "读取指定名称的报表变量或参数值。", "object", 18, -2, true),
        new("GetTotalValue", "GetTotalValue(\"\")", "method", "object? GetTotalValue(string name)", "读取指定名称的声明式运行汇总值。", "decimal", 26, -2, true),
        new("FindObject", "FindObject(\"\")", "method", "object? FindObject(string name)", "按名称查找报表中的页面、报表带或组件对象。", "object", 22, -2, true),
        new("Calc", "Calc(\"\")", "method", "object? Calc(string expression)", "在当前运行上下文中计算报表表达式。", "object", 16, -2),
        new("Abort", "Abort()", "method", "void Abort()", "协作中止当前报表准备过程。", "void", 10),
        new("IsRunning", "IsRunning", "property", "bool", "指示当前报表是否处于运行阶段。", "bool", 8),
        new("Aborted", "Aborted", "property", "bool", "指示当前报表准备是否已被中止。", "bool", 8),
        new("NeedRefresh", "NeedRefresh", "property", "bool", "请求宿主在当前准备完成后刷新报表。", "bool", 6),
        new("Document", "Document", "property", "ReportDocument", "获取当前报表文档根模型。", "ReportDocument", 5),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> ParametersMembers =
    [
        new("Get", "Get(\"\")", "method", "object? Get(string name)", "按参数名称读取当前参数值。", "object", 30, -2, true),
        new("Set", "Set(\"\", )", "method", "void Set(string name, object? value)", "更新运行期参数值。", "void", 25, -4, true),
        new("Contains", "Contains(\"\")", "method", "bool Contains(string name)", "检查指定参数是否存在。", "bool", 20, -2, true),
        new("Names", "Names", "property", "IEnumerable<string>", "获取全部参数名称集合。", "IEnumerable", 10),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> RowMembers =
    [
        new("GetValue", "GetValue(\"\")", "method", "object? GetValue(string fieldName)", "读取当前数据行中指定列的值。", "object", 30, -2),
        new("Values", "Values", "property", "IReadOnlyDictionary<string, object?>", "获取当前数据行的列值字典。", "object", 15),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> CheckBoxMembers =
    [
        new("Checked", "Checked", "property", "bool", "获取或设置复选框是否处于勾选状态（支持只读显示规则识别）。", "bool", 40),
        new("Text", "Text", "property", "string", "获取或设置复选框旁边的说明文字。", "string", 18),
        new("CheckedSymbol", "CheckedSymbol", "property", "CheckBoxSymbol", "获取或设置勾选时显示的符号样式。", "object", 8),
        new("UncheckedSymbol", "UncheckedSymbol", "property", "CheckBoxSymbol", "获取或设置未勾选时显示的符号样式。", "object", 6),
        ..CommonComponentMembers
    ];

    private static readonly IReadOnlyList<MemberDescriptor> TextMembers =
    [
        new("Text", "Text", "property", "string", "获取或设置文本组件显示的文字内容。", "string", 40),
        new("TextColor", "TextColor", "property", "Color", "获取或设置文字颜色（常见逐行变色规则可自动识别）。", "Color", 30),
        new("Font", "Font", "property", "Font", "获取或设置文本字体。", "object", 15),
        new("HideZeros", "HideZeros", "property", "bool", "是否隐藏零值。", "bool", 10),
        new("NullValue", "NullValue", "property", "string", "空值时的替代显示文本。", "string", 10),
        ..CommonComponentMembers.Where(item => item.Name != "TextColor")
    ];

    private static readonly IReadOnlyList<MemberDescriptor> PictureMembers =
    [
        new("Image", "Image", "property", "Image?", "获取或设置图片框显示的内嵌图像对象。", "object", 35),
        new("ImageLocation", "ImageLocation", "property", "string", "获取或设置图片路径或地址。", "string", 25),
        new("DataColumn", "DataColumn", "property", "string", "获取或设置绑定的图片数据列。", "string", 20),
        new("Transparency", "Transparency", "property", "double", "获取或设置图片透明度（0 到 1）。", "double", 10),
        ..CommonComponentMembers
    ];

    private static readonly IReadOnlyList<MemberDescriptor> TableMembers =
    [
        new("RowCount", "RowCount", "property", "int", "获取表格总行数。", "int", 28),
        new("ColumnCount", "ColumnCount", "property", "int", "获取表格总列数。", "int", 28),
        new("PrintRow", "PrintRow()", "method", "void PrintRow(int index)", "在 ManualBuild 事件中输出指定索引行。", "void", 25, -1),
        new("PrintColumns", "PrintColumns()", "method", "void PrintColumns()", "在 ManualBuild 事件中输出当前行的全部列。", "void", 22),
        ..CommonComponentMembers
    ];

    private static readonly IReadOnlyList<MemberDescriptor> LineMembers =
    [
        new("Visible", "Visible", "property", "bool", "获取或设置直线是否可见（逐行横线显隐规则可识别）。", "bool", 35),
        new("Color", "Color", "property", "string", "获取或设置线条颜色。", "string", 20),
        new("Border", "Border", "property", "Border", "获取线条边框与线宽设置。", "object", 15),
        ..CommonComponentMembers.Where(item => item.Name != "Visible")
    ];

    private static readonly IReadOnlyList<MemberDescriptor> BandMembers =
    [
        new("Visible", "Visible", "property", "bool", "获取或设置报表带是否输出。", "bool", 35),
        new("Height", "Height", "property", "double", "获取或设置报表带高度（毫米）。", "double", 22),
        new("CanShrink", "CanShrink", "property", "bool", "内容较少时是否自动收缩带高。", "bool", 15),
        new("CanBreak", "CanBreak", "property", "bool", "页面空间不足时是否允许跨页拆分。", "bool", 15),
        new("Name", "Name", "property", "string", "获取报表带名称。", "string", 12),
        new("DataSource", "DataSource", "property", "DataSourceBase?", "获取当前数据带绑定的数据源。", "DataSource", 18),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> StringMembers =
    [
        new("Trim", "Trim()", "method", "string Trim()", "移除字符串首尾空白字符。", "string", 40),
        new("TrimStart", "TrimStart()", "method", "string TrimStart()", "移除字符串开头空白字符。", "string", 18),
        new("TrimEnd", "TrimEnd()", "method", "string TrimEnd()", "移除字符串末尾空白字符。", "string", 18),
        new("Contains", "Contains(\"\")", "method", "bool Contains(string value)", "判断字符串是否包含指定子串。", "bool", 32, -2),
        new("StartsWith", "StartsWith(\"\")", "method", "bool StartsWith(string value)", "判断字符串是否以指定前缀开头。", "bool", 26, -2),
        new("EndsWith", "EndsWith(\"\")", "method", "bool EndsWith(string value)", "判断字符串是否以指定后缀结尾。", "bool", 26, -2),
        new("Equals", "Equals(\"\")", "method", "bool Equals(string? value)", "判断与目标字符串是否相等。", "bool", 24, -2),
        new("Replace", "Replace(\"\", \"\")", "method", "string Replace(string oldValue, string newValue)", "替换指定子串并返回新字符串。", "string", 22, -6),
        new("Substring", "Substring()", "method", "string Substring(int startIndex)", "按起止位置截取子字符串。", "string", 20, -1),
        new("Split", "Split(',')", "method", "string[] Split(char separator)", "按分隔符拆分字符串为数组。", "string[]", 18, -2),
        new("ToUpper", "ToUpper()", "method", "string ToUpper()", "转换为大写形式。", "string", 14),
        new("ToLower", "ToLower()", "method", "string ToLower()", "转换为小写形式。", "string", 14),
        new("Length", "Length", "property", "int", "获取字符串字符长度。", "int", 28),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> StringStaticMembers =
    [
        new("IsNullOrWhiteSpace", "IsNullOrWhiteSpace()", "method", "bool string.IsNullOrWhiteSpace(string? value)", "判断字符串为 null、空串或仅含空白。", "bool", 40, -1),
        new("IsNullOrEmpty", "IsNullOrEmpty()", "method", "bool string.IsNullOrEmpty(string? value)", "判断字符串为 null 或空串。", "bool", 35, -1),
        new("Join", "Join(\", \", )", "method", "string string.Join(string separator, ...)", "用分隔符拼接多个字符串。", "string", 20, -1),
        new("Format", "Format(\"\", )", "method", "string string.Format(string format, ...)", "按格式模板拼接字符串。", "string", 18, -4),
        new("Equals", "Equals(, )", "method", "bool string.Equals(string? a, string? b)", "比较两个字符串是否相等。", "bool", 16, -3),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> ObjectMembers =
    [
        new("ToString", "ToString()", "method", "string? ToString()", "将对象转换为字符串表示。", "string", 38),
        new("Equals", "Equals()", "method", "bool Equals(object? obj)", "比较对象值是否相等。", "bool", 18, -1),
        new("GetType", "GetType()", "method", "Type GetType()", "获取当前实例的运行时类型。", "Type", 10),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> NumericMembers =
    [
        new("ToString", "ToString(\"0.00\")", "method", "string ToString(string? format)", "按指定数字格式转换为字符串。", "string", 35, -2),
        new("CompareTo", "CompareTo()", "method", "int CompareTo(value)", "与另一个数值比较大小。", "int", 12, -1),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> DateTimeMembers =
    [
        new("ToString", "ToString(\"yyyy-MM-dd\")", "method", "string ToString(string format)", "按日期格式模板输出文本。", "string", 36, -2),
        new("Year", "Year", "property", "int", "年份部分。", "int", 24),
        new("Month", "Month", "property", "int", "月份部分（1–12）。", "int", 24),
        new("Day", "Day", "property", "int", "日期部分（1–31）。", "int", 24),
        new("Hour", "Hour", "property", "int", "小时部分。", "int", 16),
        new("Minute", "Minute", "property", "int", "分钟部分。", "int", 16),
        new("Date", "Date", "property", "DateTime", "仅保留日期部分（时间为 00:00:00）。", "DateTime", 18),
        new("AddDays", "AddDays()", "method", "DateTime AddDays(double value)", "增减指定天数。", "DateTime", 18, -1),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> DateTimeStaticMembers =
    [
        new("Now", "Now", "property", "DateTime", "当前本地日期与时间。", "DateTime", 36),
        new("Today", "Today", "property", "DateTime", "当前本地日期（零点）。", "DateTime", 30),
        new("TryParse", "TryParse(, out )", "method", "bool DateTime.TryParse(string? s, out DateTime result)", "安全解析日期字符串。", "bool", 24, -7),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> ConvertStaticMembers =
    [
        new("ToString", "ToString()", "method", "string Convert.ToString(object? value)", "将值安全转换为字符串（null 返回空串）。", "string", 36, -1),
        new("ToDecimal", "ToDecimal()", "method", "decimal Convert.ToDecimal(object? value)", "将值转换为 decimal 金额/高精度数值。", "decimal", 32, -1),
        new("ToInt32", "ToInt32()", "method", "int Convert.ToInt32(object? value)", "将值转换为 32 位整数。", "int", 30, -1),
        new("ToDouble", "ToDouble()", "method", "double Convert.ToDouble(object? value)", "将值转换为双精度浮点数。", "double", 26, -1),
        new("ToBoolean", "ToBoolean()", "method", "bool Convert.ToBoolean(object? value)", "将值转换为布尔值。", "bool", 24, -1),
        new("ToDateTime", "ToDateTime()", "method", "DateTime Convert.ToDateTime(object? value)", "将值转换为日期时间。", "DateTime", 22, -1),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> MathStaticMembers =
    [
        new("Round", "Round(, 2)", "method", "decimal Math.Round(decimal d, int decimals)", "按指定小数位四舍五入。", "decimal", 32, -4),
        new("Abs", "Abs()", "method", "decimal Math.Abs(decimal value)", "返回绝对值。", "decimal", 26, -1),
        new("Max", "Max(, )", "method", "T Math.Max(val1, val2)", "返回两个值中的较大值。", "double", 22, -3),
        new("Min", "Min(, )", "method", "T Math.Min(val1, val2)", "返回两个值中的较小值。", "double", 22, -3),
        new("Floor", "Floor()", "method", "decimal Math.Floor(decimal d)", "向下取整。", "decimal", 16, -1),
        new("Ceiling", "Ceiling()", "method", "decimal Math.Ceiling(decimal d)", "向上取整。", "decimal", 16, -1),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> ColorStaticMembers =
    [
        new("Black", "Black", "enum", "Color", "黑色。", "Color", 30),
        new("Gray", "Gray", "enum", "Color", "灰色。", "Color", 28),
        new("Red", "Red", "enum", "Color", "红色。", "Color", 28),
        new("Blue", "Blue", "enum", "Color", "蓝色。", "Color", 24),
        new("Green", "Green", "enum", "Color", "绿色。", "Color", 24),
        new("White", "White", "enum", "Color", "白色。", "Color", 20),
        new("Transparent", "Transparent", "enum", "Color", "透明色。", "Color", 20),
        new("FromArgb", "FromArgb()", "method", "Color Color.FromArgb(int r, int g, int b)", "按 RGB 构造颜色。", "Color", 18, -1),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> DecimalStaticMembers =
    [
        new("TryParse", "TryParse(, out )", "method", "bool decimal.TryParse(string? s, out decimal result)", "安全解析十进制数值（常用于只读汇总规则）。", "bool", 40, -7),
        new("Parse", "Parse()", "method", "decimal decimal.Parse(string s)", "解析十进制数值字符串。", "decimal", 20, -1),
        new("Zero", "Zero", "property", "decimal", "十进制零值 0m。", "decimal", 16),
    ];

    private static readonly IReadOnlyList<MemberDescriptor> DataSourceMembers =
    [
        new("Init", "Init()", "method", "void Init()", "重置数据源游标到首行前。", "void", 30),
        new("First", "First()", "method", "void First()", "将游标定位到首条记录。", "void", 28),
        new("Next", "Next()", "method", "void Next()", "将游标推进到下一条记录。", "void", 28),
        new("HasMoreRows", "HasMoreRows", "property", "bool", "是否还有未遍历的数据行。", "bool", 30),
        new("RowCount", "RowCount", "property", "int", "数据源当前总行数。", "int", 24),
    ];

    internal static IReadOnlyList<MemberDescriptor> GetMembersForType(string typeName) => NormalizeTypeName(typeName) switch
    {
        "ReportHost" or "IReportScriptHost" => ReportHostMembers,
        "Parameters" or "ReportParameterBag" => ParametersMembers,
        "Row" or "ReportDataRow" => RowMembers,
        "CheckBoxObject" => CheckBoxMembers,
        "TextObject" or "RichTextObject" or "CellularTextObject" or "ZipCodeObject" => TextMembers,
        "PictureObject" => PictureMembers,
        "TableObject" => TableMembers,
        "LineObject" => LineMembers,
        "ReportBand" => BandMembers,
        "DataSource" or "DataSourceBase" => DataSourceMembers,
        "string" => StringMembers,
        "string_static" => StringStaticMembers,
        "decimal_static" => DecimalStaticMembers,
        "Convert_static" => ConvertStaticMembers,
        "Math_static" => MathStaticMembers,
        "DateTime_static" => DateTimeStaticMembers,
        "Color_static" => ColorStaticMembers,
        "DateTime" => DateTimeMembers,
        "decimal" or "int" or "double" or "float" or "long" => NumericMembers,
        _ => ObjectMembers,
    };

    internal static IReadOnlyList<MemberDescriptor> GetMembersForComponent(ReportComponent component) => component switch
    {
        CheckBoxObject => CheckBoxMembers,
        TextObject or RichTextObject => TextMembers,
        PictureObject => PictureMembers,
        TableObject => TableMembers,
        LineObject => LineMembers,
        _ => CommonComponentMembers,
    };

    internal static string GetComponentTypeName(ReportComponent component) => component.GetType().Name;

    internal static string GetComponentFriendlyType(ReportComponent component) => component switch
    {
        CheckBoxObject => "复选框 (CheckBoxObject)",
        ZipCodeObject => "邮编文本 (ZipCodeObject)",
        CellularTextObject => "分格文本 (CellularTextObject)",
        TextObject => "文本 (TextObject)",
        RichTextObject => "富文本 (RichTextObject)",
        PictureObject => "图片 (PictureObject)",
        TableObject => "表格 (TableObject)",
        MatrixObject => "交叉表 (MatrixObject)",
        LineObject => "直线 (LineObject)",
        ShapeObject => "形状 (ShapeObject)",
        BarcodeObject => "条码 (BarcodeObject)",
        ChartObject => "图表 (ChartObject)",
        GaugeObject => "仪表 (GaugeObject)",
        MapObject => "地图 (MapObject)",
        ContainerObject => "容器 (ContainerObject)",
        SubreportObject => "子报表 (SubreportObject)",
        RFIDLabel => "RFID 标签 (RFIDLabel)",
        DigitalSignatureObject => "待签名域 (DigitalSignatureObject)",
        _ => component.GetType().Name,
    };

    internal static IReadOnlyList<ReportScriptCompletionItem> GlobalSymbols { get; } =
    [
        new("Report", "Report", "variable", "IReportScriptHost", "当前报表宿主对象，可调用 GetColumnValue、GetParameterValue、FindObject 等方法。", 50),
        new("Parameters", "Parameters", "variable", "ReportParameterBag", "当前报表参数集合。", 42),
        new("Row", "Row", "variable", "ReportDataRow?", "当前活动数据行。", 40),
        new("Page", "Page", "property", "int", "当前逻辑页码（随分组重置）。", 32),
        new("AbsolutePage", "AbsolutePage", "property", "int", "当前绝对物理页码。", 28),
        new("TotalPages", "TotalPages", "property", "int", "当前报表总页数（双遍渲染时可用）。", 28),
        new("FormatNumber", "FormatNumber(, 2)", "method", "string FormatNumber(object? value, int digits)", "按区域格式输出数值并指定小数位数。", 34, -4),
        new("Convert", "Convert", "class", "System.Convert", "常用数据类型转换工具类。", 24),
        new("DateTime", "DateTime", "class", "System.DateTime", "日期与时间类型。", 24),
        new("Math", "Math", "class", "System.Math", "数学计算工具类。", 20),
        new("Color", "Color", "class", "System.Drawing.Color", "颜色常量（如 Color.Gray、Color.Red、Color.Black）。", 22),
    ];

    internal static IReadOnlyList<ReportScriptCompletionItem> Snippets { get; } =
    [
        new("getcol", "object raw = Report.GetColumnValue(\"\");\nstring value = raw == null ? \"\" : raw.ToString().Trim();", "snippet", "读取并规范化字段文本", "按只读显示规则推荐写法读取数据源字段并去除首尾空白。", 36, -59, true),
        new("if (condition)", "if ()\n{\n    \n}", "snippet", "if 条件语句", "插入标准 if 代码块。", 12, -10),
        new("switch (value)", "switch (value)\n{\n    case \"\":\n        break;\n    default:\n        break;\n}", "snippet", "switch 多分支语句", "插入带默认分支的 switch 代码块（支持复选框多选只读规则）。", 14, -45),
    ];

    internal static IReadOnlyList<ReportScriptCompletionItem> Keywords { get; } =
        new[]
        {
            "string", "object", "bool", "int", "decimal", "double", "var",
            "if", "else", "switch", "case", "default", "break", "return",
            "for", "foreach", "while", "true", "false", "null",
            "private", "public", "void", "using", "namespace", "class", "out", "new"
        }
        .Select(keyword => new ReportScriptCompletionItem(keyword, keyword, "keyword", "C# 关键字", $"C# 语言关键字 `{keyword}`。", 5))
        .ToArray();

    internal static string NormalizeTypeName(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType)) return "object";
        string cleaned = rawType.Trim().TrimEnd('?');
        int dot = cleaned.LastIndexOf('.');
        string shortName = dot >= 0 ? cleaned[(dot + 1)..] : cleaned;
        return shortName switch
        {
            "String" or "string" => "string",
            "Object" or "object" => "object",
            "Boolean" or "bool" => "bool",
            "Int32" or "Int64" or "int" or "long" => "int",
            "Decimal" or "decimal" => "decimal",
            "Double" or "Single" or "double" or "float" => "double",
            "DateTime" => "DateTime",
            "Color" => "Color",
            _ => shortName,
        };
    }
}

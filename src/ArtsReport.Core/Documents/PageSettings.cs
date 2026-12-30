using System.Globalization;

namespace ArtsReport.Core;

/// <summary>
/// 定义页面双面打印模式，对应 FastReport Duplex。
/// </summary>
public enum PageDuplex
{
    /// <summary>沿用打印机默认设置。</summary>
    Default,

    /// <summary>单面打印。</summary>
    Simplex,

    /// <summary>双面长边翻转（垂直）。</summary>
    Vertical,

    /// <summary>双面短边翻转（水平）。</summary>
    Horizontal,
}

/// <summary>
/// 表示页面尺寸、方向和边距等打印版式设置。
/// </summary>
public sealed class PageSettings
{
    /// <summary>
    /// 获取或设置页面宽度，单位为毫米。
    /// </summary>
    public double Width { get; set; } = 210;

    /// <summary>
    /// 获取或设置页面高度，单位为毫米。
    /// </summary>
    public double Height { get; set; } = 297;

    /// <summary>
    /// 获取或设置左边距，单位为毫米。
    /// </summary>
    public double LeftMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置右边距，单位为毫米。
    /// </summary>
    public double RightMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置上边距，单位为毫米。
    /// </summary>
    public double TopMargin { get; set; } = 10;

    /// <summary>
    /// 获取或设置下边距，单位为毫米。
    /// </summary>
    public double BottomMargin { get; set; } = 10;

    /// <summary>获取或设置正文的页面分栏数，单栏保持普通页布局。多栏按先纵向再横向的顺序填充记录。</summary>
    public int ColumnCount { get; set; } = 1;

    /// <summary>获取或设置每个页面栏位的宽度，单位为毫米。零表示按可打印宽度与栏数自动均分。</summary>
    public double ColumnWidth { get; set; }

    /// <summary>获取或设置各栏相对正文左边界的毫米偏移。空集合表示从零开始紧邻排列。</summary>
    public List<double> ColumnPositions { get; set; } = [];

    /// <summary>解析与 FRX 一致、以半角逗号分隔的毫米坐标。空白代表自动排列，坐标范围由页面设置统一校验。</summary>
    /// <param name="text">用户输入或模板保存的可选起点列表，小数点使用英文句点。</param>
    /// <param name="positions">解析成功时按声明顺序返回全部起点，失败时返回空集合。</param>
    /// <returns>仅所有值都是有限数字，且未超过栏数上限时返回真。</returns>
    public static bool TryParseColumnPositions(string? text, out List<double> positions)
    {
        positions = [];
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (string token in text.Split(',', 257))
        {
            if (positions.Count == 256 ||
                !double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            {
                positions.Clear();
                return false;
            }
            positions.Add(value);
        }
        return true;
    }

    /// <summary>核对页面正文分栏能否按指定宽度和起点排入可打印区域。容许毫米转换引起的千分之一毫米误差。</summary>
    /// <returns>有效时返回空值，否则返回可直接在设计器或导入诊断中显示的原因。</returns>
    public string? GetColumnError()
    {
        if (ColumnCount is < 1 or > 256) return "页面分栏数必须在 1 至 256 之间。";
        if (!double.IsFinite(ColumnWidth) || ColumnWidth < 0) return "页面栏宽必须是非负的有限数值。";
        if (ColumnPositions is null || ColumnPositions.Count != 0 && ColumnPositions.Count != ColumnCount)
            return "页面各栏起点数量必须与分栏数一致，或全部留空。";
        if (ColumnCount == 1 && ColumnPositions.Count == 0 && ColumnWidth == 0) return null;
        double available = Width - LeftMargin - RightMargin;
        double width = ColumnWidth > 0 ? ColumnWidth : available / ColumnCount;
        if (!double.IsFinite(available) || available <= 0 || width * ColumnCount > available + 0.001)
            return "页面分栏总宽度超过可打印宽度。";
        double previousEnd = 0;
        foreach (double position in ColumnPositions)
        {
            if (!double.IsFinite(position) || position < 0 || position < previousEnd - 0.001 ||
                position + width > available + 0.001)
                return "页面各栏起点须由左向右排列，不能重叠或超出可打印范围。";
            previousEnd = position + width;
        }
        return null;
    }

    /// <summary>
    /// 获取或设置页面方向。
    /// </summary>
    public PageOrientation Orientation { get; set; } = PageOrientation.Portrait;

    /// <summary>
    /// 获取或设置是否启用无限高度模式（常用于热敏小票与连续长表单）；开启时页面高度随正文自动扩展且不按高度拆页。
    /// </summary>
    public bool UnlimitedHeight { get; set; }

    /// <summary>获取或设置是否允许横向扩展纸张以容纳完整的宽表和交叉表。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UnlimitedWidth { get; set; }

    /// <summary>
    /// 获取或设置偶数页是否左右镜像边距（常用于双面装订）。
    /// </summary>
    public bool MirrorMargins { get; set; }

    /// <summary>
    /// 获取或设置页面双面打印模式。
    /// </summary>
    public PageDuplex Duplex { get; set; } = PageDuplex.Default;
}

using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Desktop.Shared.Preview;

/// <summary>单次编辑的断打输入。未确认的文本与当前预览分离，切换方式仅校验当前可见字段。</summary>
internal sealed class ContinuationDraft
{
    /// <summary>取整单实际排出的首个明细带作为定位参考。空表和纯静态页面没有可断打的行。</summary>
    /// <param name="full">窗口当前准备批次的完整布局。</param>
    /// <returns>用于建议首行位置和行距的明细带，缺少明细时返回空。</returns>
    internal static LayoutBand? FindFirstRow(ReportLayoutDocument? full) =>
        full?.Pages.SelectMany(page => page.Bands).FirstOrDefault(band => band.Kind == ReportBandKind.Data);

    /// <summary>从上次成功的设置恢复输入。首次编辑可参考整单明细带位置和高度，纸面起始行需用户指定。</summary>
    /// <param name="active">仅当前窗口生效的断打设置，整单模式为空。</param>
    /// <param name="firstRow">整单中第一个数据带，用于建议纸面首行和行距，未找到时留空。</param>
    internal ContinuationDraft(PrintContinuation? active, LayoutBand? firstRow)
    {
        PrintedRows = (active?.SkipRows ?? 0).ToString(CultureInfo.CurrentCulture);
        PositionMode = active is { StartRow: null } ? 1 : 0;
        StartRow = active?.StartRow?.ToString(CultureInfo.CurrentCulture) ?? "";
        RowHeight = PositionMode == 0 && active is not null
            ? active.RowHeightMillimeters.ToString(CultureInfo.CurrentCulture)
            : firstRow?.Bounds.Height.ToString("0.###", CultureInfo.CurrentCulture) ?? "";
        FirstRowTop = PositionMode == 0 && active is not null
            ? active.TopMillimeters.ToString(CultureInfo.CurrentCulture)
            : firstRow?.Bounds.Top.ToString("0.###", CultureInfo.CurrentCulture) ?? "";
        StartTop = PositionMode == 1 ? active!.TopMillimeters.ToString(CultureInfo.CurrentCulture) : "";
    }

    /// <summary>已在纸上完成的业务记录数。数据源本身只有新增记录时填零。</summary>
    public string PrintedRows { get; set; }

    /// <summary>定位选项索引。零按纸面行号，一按纸顶距离。</summary>
    public int PositionMode { get; set; }

    /// <summary>从一开始计数的纸面行号，与业务记录数互相独立。</summary>
    public string StartRow { get; set; }

    /// <summary>纸面上两行起点的毫米距离。</summary>
    public string RowHeight { get; set; }

    /// <summary>纸面第一行距纸顶的毫米数。</summary>
    public string FirstRowTop { get; set; }

    /// <summary>按距离定位时，新增数据起点距纸顶的毫米数。</summary>
    public string StartTop { get; set; }

    /// <summary>把界面输入一次性转成不可变参数，行号和距离边界交给公共模型校验。</summary>
    /// <returns>仅用于当前重排的断打参数。</returns>
    /// <exception cref="FormatException">当前定位方式的必填数字无效。</exception>
    /// <exception cref="ArgumentOutOfRangeException">参数不满足纸面定位规则。</exception>
    internal PrintContinuation Read()
    {
        if (!int.TryParse(PrintedRows, out int skip)) throw new FormatException("已印条数请填写非负整数。");
        bool byRow = PositionMode == 0;
        int row = 0;
        if (byRow && !int.TryParse(StartRow, out row)) throw new FormatException("请填写纸面起始行号，从 1 开始。");
        var settings = new PrintContinuation
        {
            SkipRows = skip,
            StartRow = byRow ? row : null,
            TopMillimeters = byRow ? Millimeters(FirstRowTop, "首行距纸顶") : Millimeters(StartTop, "起始位置距纸顶"),
            RowHeightMillimeters = byRow ? Millimeters(RowHeight, "行距") : 0,
        };
        _ = settings.GetStartMillimeters();
        return settings;
    }

    /// <summary>接受当前区域的小数点或英文句点，不将千位分隔符误读为坐标。</summary>
    /// <param name="text">用户输入的距离。</param>
    /// <param name="field">错误提示使用的中文字段名。</param>
    /// <returns>有限的毫米数，符号约束由公共模型决定。</returns>
    /// <exception cref="FormatException">输入不是可用的十进制距离。</exception>
    private static double Millimeters(string text, string field)
    {
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        string number = text.Trim();
        if ((double.TryParse(number, style, CultureInfo.CurrentCulture, out double value)
             || double.TryParse(number, style, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value))
            return value;
        throw new FormatException($"请填写有效的{field}，单位为毫米。");
    }
}

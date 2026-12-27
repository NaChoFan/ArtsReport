using System.Globalization;

namespace ArtsReport.Export.Excel;

internal static partial class XlsxWorkbookWriter
{
    /// <summary>在创建ZIP前验证并规范页签颜色，捕获逐表映射；命中null表示恢复Excel默认颜色。</summary>
    /// <param name="options">本次格式策略。</param>
    /// <param name="sheetCount">实际输出工作表数，包括空文档兜底表。</param>
    /// <param name="cancellationToken">逐条配置捕获时复核合作取消。</param>
    /// <returns>统一ARGB颜色及逐表覆盖快照。</returns>
    private static (string? DefaultColor, IReadOnlyDictionary<int, string?>? Overrides) SnapshotWorksheetTabColors(
        XlsxExportOptions options, int sheetCount, CancellationToken cancellationToken)
    {
        string? defaultColor = NormalizeTabColor(options.TabColor, nameof(XlsxExportOptions.TabColor));
        if (options.WorksheetTabColors is null) return (defaultColor, null);
        Dictionary<int, string?> snapshot = new();
        foreach ((int number, string? color) in options.WorksheetTabColors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateWorksheetNumber(number, sheetCount, nameof(XlsxExportOptions.WorksheetTabColors));
            string parameter = $"{nameof(XlsxExportOptions.WorksheetTabColors)}[{number.ToString(CultureInfo.InvariantCulture)}]";
            if (!snapshot.TryAdd(number, NormalizeTabColor(color, parameter)))
                throw new ArgumentException("XLSX页签颜色配置不能重复指定同一工作表。", nameof(XlsxExportOptions.WorksheetTabColors));
        }
        return (defaultColor, snapshot);
    }

    /// <summary>检查冻结和颜色策略共用的一基输出序号边界，避免不存在的表被静默忽略。</summary>
    /// <param name="number">调用方指定的工作表序号。</param>
    /// <param name="sheetCount">实际输出工作表数。</param>
    /// <param name="parameterName">异常所指向的格式选项属性。</param>
    /// <exception cref="ArgumentOutOfRangeException">序号为非正值或超出本次输出范围。</exception>
    private static void ValidateWorksheetNumber(int number, int sheetCount, string parameterName)
    {
        if (number < 1 || number > sheetCount)
            throw new ArgumentOutOfRangeException(parameterName, number,
                "XLSX配置的工作表序号必须从1开始，并指向本次实际输出的工作表。");
    }

    /// <summary>严格校验新页签颜色，再复用现有ARGB规范；不改变历史单元格和绘图颜色的宽松回退规则。</summary>
    /// <param name="color">可空RGB/ARGB十六进制；允许首尾空白及一个#前缀。</param>
    /// <param name="parameterName">统一选项名或包含逐表序号的参数路径。</param>
    /// <returns>大写8位ARGB；null保持默认。</returns>
    /// <exception cref="ArgumentException">非空颜色不符合6位RGB或8位ARGB格式。</exception>
    private static string? NormalizeTabColor(string? color, string parameterName)
    {
        if (color is null) return null;
        string value = color.Trim();
        if (value.StartsWith('#')) value = value[1..];
        if ((value.Length != 6 && value.Length != 8) || !value.All(Uri.IsHexDigit))
            throw new ArgumentException("XLSX页签颜色必须为6位RGB或8位ARGB十六进制，可带一个#前缀；null表示默认颜色。", parameterName);
        return NormalizeArgb(value);
    }
}

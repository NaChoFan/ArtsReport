using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>识别首遍按顺序收集组尾计数、终遍按一基组号读取相同列表的声明。只核对结构，不运行脚本。</summary>
internal static class GroupHeaderCount
{
    private static readonly Regex Declaration = new(
        """\A(?:using[\w.]+;)*namespaceFastReport\{publicclassReportScript\{""" +
        """privateint(?<field>\w+);privateList<int>(?<list>\w+)=newList<int>\(\);""" +
        """privatevoid(?<header>\w+)\(object\w+,EventArgs\w+\)\{int(?<index>\w+)=\(\(Int32\)Report\.GetVariableValue\("Row#"\)\);""" +
        """if\(Engine\.FinalPass\)\k<field>=\k<list>\[\k<index>-1\];\}""" +
        """privatevoid(?<footer>\w+)\(object\w+,EventArgs\w+\)\{int(?<value>\w+)=\(int\)Report\.GetTotalValue\("(?<total>\w+)"\);""" +
        """if\(!Engine\.FinalPass\)\k<list>\.Add\(\k<value>\);\}\}\}\z""",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>核对两个带的实际事件绑定及计数范围，返回只在当前组头可读取的变量名。</summary>
    internal static string? Resolve(ReportDocument? report, ReportBand data, ReportBand header, ReportBand? footer)
    {
        if (report is not { DoublePass: true, ScriptCode: { Length: > 0 and <= 16384 } source }
            || footer is null || string.IsNullOrWhiteSpace(footer.BeforePrintEvent)
            || string.IsNullOrWhiteSpace(header.BeforePrintEvent)) return null;
        // 允许独立说明和行尾注释。受支持的字符串仅为 Row# 和总计标识符，均不包含斜杠。
        var code = source.Split(['\r', '\n']).SelectMany(line => line.Split("//", 2)[0]).Where(c => !char.IsWhiteSpace(c));
        Match match;
        try { match = Declaration.Match(new string(code.ToArray())); }
        catch (RegexMatchTimeoutException) { return null; }
        if (!match.Success || match.Groups["header"].Value != header.BeforePrintEvent
            || match.Groups["footer"].Value != footer.BeforePrintEvent
            || !GroupCountRank.BindsCount(report, data, footer, match.Groups["total"].Value)) return null;
        string field = match.Groups["field"].Value;
        return report.Totals.Any(total => string.Equals(total.Name, field, StringComparison.OrdinalIgnoreCase)) ? null : field;
    }
}

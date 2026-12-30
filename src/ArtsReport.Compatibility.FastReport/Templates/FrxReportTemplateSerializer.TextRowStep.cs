using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>严格识别单一整数偏移量、打印前设置文本左边距及固定步长这三条声明。保留原始脚本，不执行任何代码。</summary>
    /// <param name="root">本次加载的报表节点，作用域限于同一文档中唯一的直接数据带文本。</param>
    /// <param name="script">待识别的完整脚本。</param>
    /// <param name="options">无法静态确认时用于诊断或拒绝导入。</param>
    private static void ProjectTextRowStep(XElement root, string script, ReportLoadOptions options)
    {
        if (string.IsNullOrEmpty(script) || !Regex.IsMatch(script, @"\.\s*Left\s*(?:[+-]?=)", RegexOptions.NonBacktracking)) return;
        var candidates = root.Elements("ReportPage").SelectMany(page => page.Descendants("TextObject"))
            .Where(text => !string.IsNullOrWhiteSpace((string?)text.Attribute("BeforePrintEvent"))).Take(2).ToArray();
        if (candidates.Length == 0) return;
        if (candidates is [var target] && target.Parent?.Name == "DataBand" && target.Attribute("Name") is { } name &&
            root.Elements("ReportPage").SelectMany(page => page.Descendants()).Count(item => (string?)item.Attribute("Name") == name.Value) == 1 &&
            (string?)root.Attribute("ScriptLanguage") is null or "CSharp" && root.Attribute("ScriptText") is null &&
            root.Elements("ScriptText").Count() == 1 && script.Length <= 16384 &&
            TryParseTextRowStep(script, name.Value, (string)target.Attribute("BeforePrintEvent")!, out var start, out var step))
        {
            // 设计器另存后使用用户编辑的起点和步长，即使明确把步长改回零也不能再以旧脚本覆盖。
            if (target.Attribute("ArtsReport.RowStepX") is null)
            {
                target.SetAttributeValue("Left", start);
                target.SetAttributeValue("ArtsReport.RowStepX", FromFastReportUnits(step).ToString("R", CultureInfo.InvariantCulture));
            }
            return;
        }
        ReportUnsupported(candidates[0], options, "FRX_TEXT_ROW_STEP_UNSUPPORTED",
            "无法将打印前的横向位置脚本完整映射到唯一的数据带文本与固定步长，脚本未执行。");
    }

    /// <summary>只匹配完整的方法体及其唯一状态变量，拒绝其他赋值、调用、名称错配和超范围常量。</summary>
    /// <param name="script">通过长度检查的原始文本。</param>
    /// <param name="objectName">目标文本内部名。</param>
    /// <param name="handler">模板声明的打印前方法名。</param>
    /// <param name="start">首个记录的原生左边距。</param>
    /// <param name="step">每个记录在原生坐标系中的增量。</param>
    /// <returns>只有全部语法与绑定一致时返回真。</returns>
    private static bool TryParseTextRowStep(string script, string objectName, string handler, out int start, out int step)
    {
        start = step = 0;
        const string pattern = """
            \A\s*(?:using\s+[a-zA-Z_]\w*(?:\.[a-zA-Z_]\w*)*\s*;\s*)*
            namespace\s+FastReport\s*\{\s*public\s+class\s+ReportScript\s*\{\s*
            private\s+int\s+(?<variable>[a-zA-Z_]\w*)\s*=\s*(?<start>-?[0-9]+)\s*;\s*
            private\s+void\s+(?<method>[a-zA-Z_]\w*)\s*\(\s*object\s+sender\s*,\s*EventArgs\s+e\s*\)\s*\{\s*
            (?<target>[a-zA-Z_]\w*)\s*\.\s*Left\s*=\s*\k<variable>\s*;\s*
            \k<variable>\s*(?<direction>[+-])=\s*(?<step>[0-9]+)\s*;\s*\}\s*\}\s*\}\s*\z
            """;
        Match match;
        try
        {
            match = Regex.Match(script, pattern, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (RegexMatchTimeoutException) { return false; }
        if (!match.Success || match.Groups["method"].Value != handler || match.Groups["target"].Value != objectName ||
            match.Groups["variable"].Value is "sender" or "e" || match.Groups["variable"].Value == objectName ||
            !int.TryParse(match.Groups["start"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out start) ||
            !int.TryParse(match.Groups["step"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out step)) return false;
        if (match.Groups["direction"].Value == "-") step = -step;
        return true;
    }

    /// <summary>读取以毫米表示的可编辑步长，并把数据带和补行子带的交替背景转换为常规的行号条件。</summary>
    /// <param name="element">当前 FRX 文本对象。</param>
    /// <param name="text">接收排版规则的统一模型。</param>
    private static void ReadTextRowStyle(XElement element, TextObject text)
    {
        if (element.Attribute("ArtsReport.RowStepX") is not null)
        {
            text.RowStepX = GetDouble(element, "ArtsReport.RowStepX", double.NaN);
            if (!double.IsFinite(text.RowStepX)) throw new ReportTemplateSerializationException($"文本 {text.Name} 的横向步长必须为有限数值。");
        }
        if (element.Parent?.Name.LocalName is not ("DataBand" or "ChildBand") ||
            element.Attribute("EvenStyle") is not { } even || element.Document?.Root is not { } root ||
            (string?)element.Attribute("EvenStylePriority") is not (null or "UseFill")) return;
        var styles = root.Elements("Styles").Descendants("Style").Where(item => (string?)item.Attribute("Name") == even.Value).Take(2).ToArray();
        if (styles is not [var style] || !GetBool(style, "ApplyFill", true) ||
            NormalizeColor(GetString(style, "Fill") ?? GetString(style, "Fill.Color"), null) is not { } fill) return;
        const string condition = "[Row#] % 2 == 0";
        if (!text.ConditionalFormats.Any(item => item.Condition == condition && item.Background == fill))
            text.ConditionalFormats.Insert(0, new ReportConditionalFormat { Condition = condition, Background = fill });
    }
}

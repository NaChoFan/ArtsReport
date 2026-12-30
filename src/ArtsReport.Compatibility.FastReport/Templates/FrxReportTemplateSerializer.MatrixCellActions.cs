using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>只转换行为完整可证明的声明式标题映射和阈值标记。不执行脚本，任何多余语句或不明对象都保留原诊断。</summary>
    /// <param name="source">原生矩阵及其所属报表。</param>
    /// <returns>保留全部样式和表达式的独立投影，或未改动的原始声明。</returns>
    private static XElement ProjectMatrixCellActions(XElement source)
    {
        var script = source.Document?.Root?.Element("ScriptText")?.Value;
        if (source.Element("MatrixCells") is null || string.IsNullOrWhiteSpace(script) || script.Length > 16384) return source;
        var events = source.Descendants("TableCell").Where(item => item.Attribute("BeforePrintEvent") is not null).ToArray();
        if (events.Length == 0) return ProjectMatrixLinks(source, script);
        if (events.Length != 1) return source;
        var projected = new XElement(source);
        var cell = projected.Descendants("TableCell").Single(item => item.Attribute("BeforePrintEvent") is not null);
        string? name = GetString(cell, "Name"), handler = GetString(cell, "BeforePrintEvent");
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(handler) || !IsMatrixIdentifier(name) || !IsMatrixIdentifier(handler)) return source;
        var body = ReadMatrixScriptBody(script);
        if (body is null) return source;
        int row = cell.Parent!.ElementsBeforeSelf("TableRow").Count(), column = cell.ElementsBeforeSelf("TableCell").Count();
        int rows = projected.Element("MatrixRows")?.Elements("Header").Count() ?? 0;
        int columns = projected.Element("MatrixColumns")?.Elements("Header").Count() ?? 0;
        if (row < columns && column == rows)
        {
            var target = projected.Element("MatrixColumns")!.Elements("Header").ElementAt(row);
            if (!TryMapDimensionLabels(target, body, name, handler)) return source;
        }
        else if (row == columns && column == rows && rows == 1 && columns == 1 && projected.Element("MatrixCells")!.Elements("Cell").Count() == 1)
        {
            if (!TryMapMatrixIndicators(projected, cell, body, name, handler)) return source;
        }
        else return source;
        cell.Attribute("BeforePrintEvent")!.Remove();
        AttachMatrixProjectionContext(source, projected);
        return projected;
    }

    /// <summary>只接受普通标识符，禁止将任意节点内容插入后续语法匹配。</summary>
    private static bool IsMatrixIdentifier(string name) => name.Length <= 128 && Regex.IsMatch(name, @"\A[a-zA-Z_]\w*\z", RegexOptions.CultureInvariant);

    /// <summary>读取单一报表类的全部声明和方法。行注释只能占据单独一行，语句不允许截取匹配。</summary>
    private static string? ReadMatrixScriptBody(string script)
    {
        string text = Regex.Replace(script, @"(?m)^[ \t]*//[^\n]*", "");
        var match = Regex.Match(text, @"\A\s*(?:using\s+[\w.]+\s*;\s*)*namespace\s+FastReport\s*\{\s*public\s+class\s+ReportScript\s*\{",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        if (!match.Success) return null;
        // 用完整匹配长度切分成员，不依赖不同运行时对跨行贪婪捕获组的回填策略。
        string body = text[match.Length..].TrimEnd();
        if (!body.EndsWith('}')) return null;
        body = body[..^1].TrimEnd();
        return body.EndsWith('}') ? body[..^1] : null;
    }

    /// <summary>验证私有只读使用的字符串数组、事件签名和按一开始的整数维度查表赋值。数组内容来自模板。</summary>
    private static bool TryMapDimensionLabels(XElement target, string body, string name, string handler)
    {
        const string pattern = """
            \A\s*private\s+string\[\]\s+(?<array>\w+)\s*=\s*new\s+string\[\]\s*
            \{\s*(?<names>"[^"\\\r\n]*"(?:\s*,\s*"[^"\\\r\n]*")*)\s*\}\s*;\s*
            private\s+void\s+(?<method>\w+)\s*\(\s*object\s+\w+\s*,\s*EventArgs\s+\w+\s*\)\s*
            \{\s*(?<cell>\w+)\.Text\s*=\s*(?<source>\w+)\[\s*\(int\)\s*(?<key>\w+)\.Value\s*-\s*1\s*\]\s*;\s*\}\s*\z
            """;
        var match = Regex.Match(body, pattern, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        var parts = match.Groups;
        if (!match.Success || parts["method"].Value != handler || parts["array"].Value != parts["source"].Value ||
            parts["cell"].Value != name || parts["key"].Value != name || target.Element("ArtsReport.DisplayLabel") is not null) return false;
        foreach (Match item in Regex.Matches(parts["names"].Value, "\"([^\"]*)\""))
            target.Add(new XElement("ArtsReport.DisplayLabel", item.Groups[1].Value));
        return true;
    }

    /// <summary>按完整事件体识别一组相同着色的递增阈值矩形。可见性和颜色门槛、对象顺序及作用域均须一致。</summary>
    private static bool TryMapMatrixIndicators(XElement matrix, XElement cell, string body, string name, string handler)
    {
        var shapes = cell.Elements().ToArray();
        if (shapes.Length is < 2 or > 32 || shapes.Any(item => item.Name != "ShapeObject" || item.HasElements ||
            item.Attributes().Any(a => a.Name.LocalName is not ("Name" or "Top" or "Left" or "Width" or "Height" or "Border.Color" or "Fill.Color")))) return false;
        string text = Regex.Replace(body, @"\s+", "");
        var signature = Regex.Match(text, @"\Aprivatevoid(?<event>\w+)\(object\w+,EventArgs\w+\)\{decimal(?<value>\w+)=(?<test>\w+)\.Value==null\?0:\(decimal\)(?<cast>\w+)\.Value;");
        var fields = signature.Groups;
        if (!signature.Success || fields["event"].Value != handler || fields["test"].Value != name || fields["cast"].Value != name) return false;
        text = text[signature.Length..];
        var marks = new List<MatrixIndicatorMark>();
        var clauses = new List<string>();
        foreach (var item in shapes)
        {
            string shape = GetString(item, "Name") ?? "";
            if (!IsMatrixIdentifier(shape) || marks.Any(mark => mark.Name == shape)) return false;
            var clause = Regex.Match(text, @"\A(?<name>\w+)\.Visible=(?<expr>true|(?<v>\w+)>=(?<n>-?\d+(?:\.\d+)?));");
            if (!clause.Success || clause.Groups["name"].Value != shape || (marks.Count == 0) != (clause.Groups["expr"].Value == "true")) return false;
            double? minimum = null;
            if (marks.Count > 0)
            {
                if (clause.Groups["v"].Value != fields["value"].Value ||
                    !double.TryParse(clause.Groups["n"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var limit) ||
                    !double.IsFinite(limit) || limit <= marks[^1].Minimum) return false;
                minimum = limit;
            }
            double width = GetDouble(item, "Width", 0), height = GetDouble(item, "Height", 0);
            if (!(width > 0 && height > 0 && double.IsFinite(width) && double.IsFinite(height))) return false;
            marks.Add(new()
            {
                Name = shape, Minimum = minimum, Width = FromFastReportUnits(width), Height = FromFastReportUnits(height),
                Left = FromFastReportUnits(GetDouble(item, "Left", 0)), Top = FromFastReportUnits(GetDouble(item, "Top", 0)),
                BorderColor = NormalizeColor(GetString(item, "Border.Color"), "#000000")!,
            });
            clauses.Add(clause.Groups["expr"].Value);
            text = text[clause.Length..];
        }
        string? variable = null;
        for (int index = 0; index < marks.Count; index++)
        {
            var prefix = index == 0 ? "Color" : $"if({clauses[index]})";
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var assignment = Regex.Match(text[prefix.Length..], @"\A(?<id>\w+)=Color\.(?<color>\w+);");
            if (!assignment.Success || NormalizeColor(assignment.Groups["color"].Value, null) is not string color) return false;
            variable ??= assignment.Groups["id"].Value;
            if (variable != assignment.Groups["id"].Value) return false;
            marks[index].Color = color;
            text = text[(prefix.Length + assignment.Length)..];
        }
        if (text != string.Concat(marks.Select(mark => $"{mark.Name}.Fill=newSolidFill({variable});")) + "}") return false;
        foreach (var mark in marks) matrix.Add(WriteMatrixIndicator(mark));
        cell.Elements("ShapeObject").Remove();
        return true;
    }

    /// <summary>保存可在设计器中重新配置的门槛、颜色及几何参数，使用毫米原始值。</summary>
    private static XElement WriteMatrixIndicator(MatrixIndicatorMark mark) => new("ArtsReport.Indicator",
        new XAttribute("Name", mark.Name), mark.Minimum is { } minimum ? new XAttribute("Minimum", minimum) : null,
        new XAttribute("Color", mark.Color), new XAttribute("BorderColor", mark.BorderColor), new XAttribute("Left", mark.Left),
        new XAttribute("Top", mark.Top), new XAttribute("Width", mark.Width), new XAttribute("Height", mark.Height));

    /// <summary>写入普通矩阵的行为扩展，未启用的配置不占用模板空间。</summary>
    private static void WriteMatrixCellActions(XElement element, MatrixObject matrix)
    {
        WriteMatrixLinks(element, matrix);
        foreach (var mark in matrix.Indicators) element.Add(WriteMatrixIndicator(mark));
        if (matrix.HideRowHeaders) element.SetAttributeValue("ArtsReport.HideRowHeaders", true);
        if (matrix.FollowPreviousMatrix) element.SetAttributeValue("ArtsReport.FollowPreviousMatrix", true);
    }

    /// <summary>加载已验证的行为扩展。矩形配置经过统一布局的有限数字和阈值校验。</summary>
    private static void ReadMatrixCellActions(XElement element, MatrixObject matrix, ReportLoadOptions options)
    {
        ReadMatrixLinks(element, matrix, options);
        bool hidden = matrix.RowDimensions.Count == 1 && element.Element("TableColumn") is { } physical && !GetBool(physical, "Visible", true);
        matrix.HideRowHeaders = GetBool(element, "ArtsReport.HideRowHeaders", hidden);
        var previous = element.ElementsBeforeSelf().LastOrDefault();
        bool adjacent = previous?.Name == "MatrixObject" && element.Element("MatrixCells") is not null &&
            Math.Abs(GetDouble(previous, "Top", 0) - GetDouble(element, "Top", 0)) <= .01 &&
            Math.Abs(GetDouble(previous, "Left", 0) + GetDouble(previous, "Width", 0) - GetDouble(element, "Left", 0)) <= .01;
        matrix.FollowPreviousMatrix = GetBool(element, "ArtsReport.FollowPreviousMatrix", adjacent);
        foreach (var item in element.Elements("ArtsReport.Indicator"))
        {
            matrix.Indicators.Add(new()
            {
                Name = GetString(item, "Name") ?? "", Minimum = NullableDouble(item, "Minimum"),
                Color = GetString(item, "Color") ?? "", BorderColor = GetString(item, "BorderColor") ?? "",
                Left = GetDouble(item, "Left", 0), Top = GetDouble(item, "Top", 0),
                Width = GetDouble(item, "Width", 0), Height = GetDouble(item, "Height", 0),
            });
        }
    }
}

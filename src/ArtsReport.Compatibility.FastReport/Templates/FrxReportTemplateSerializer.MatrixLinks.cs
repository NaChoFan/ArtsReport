using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>将单层维度自身的钻取与成对悬停事件投影为可编辑角色。所有事件必须只设置填充并刷新，离开色必须等于模板原色。</summary>
    /// <param name="source">原生矩阵。</param>
    /// <param name="script">原始报表脚本，仅做完整语法识别。</param>
    /// <returns>全部事件和表达式匹配时返回副本，否则保留含未知属性的原件继续诊断。</returns>
    private static XElement ProjectMatrixLinks(XElement source, string script)
    {
        if (!source.Descendants("TableCell").Any(cell => cell.Attribute("MouseEnterEvent") is not null) ||
            source.Element("MatrixColumns")?.Elements("Header").Count() != 1 || source.Element("MatrixRows")?.Elements("Header").Count() != 1 ||
            source.Element("MatrixCells")?.Elements("Cell").Count() != 1 || source.Element("ArtsReport.MatrixLink") is not null ||
            ReadMatrixScriptBody(script) is not { } body || ReadHoverHandlers(body) is not { } handlers) return source;

        var used = new HashSet<string>(StringComparer.Ordinal);
        var projected = new XElement(source);
        string? hover = null;
        foreach (var cell in projected.Descendants("TableCell").Where(cell => cell.Attribute("MouseEnterEvent") is not null).ToArray())
        {
            int row = cell.Parent!.ElementsBeforeSelf("TableRow").Count(), column = cell.ElementsBeforeSelf("TableCell").Count();
            string? role = (row, column) switch { (1, 0) => "row", (0, 1) => "column", (1, 1) => "detail", _ => null };
            var enter = GetString(cell, "MouseEnterEvent");
            var leave = GetString(cell, "MouseLeaveEvent");
            var kind = GetString(cell, "Hyperlink.Kind");
            var target = GetString(cell, kind == "DetailPage" ? "Hyperlink.DetailPageName" : "Hyperlink.DetailReportName");
            var parameter = GetString(cell, "Hyperlink.ReportParameter");
            var expression = GetString(cell, "Hyperlink.Expression");
            var expected = role == "detail" ? null : GetString(projected.Element(role == "row" ? "MatrixRows" : "MatrixColumns")!.Element("Header")!, "Expression");
            var background = ReadMatrixGlassFill(cell) ?? NormalizeColor(GetString(cell, "Fill.Color"), null);
            if (role is null || GetString(cell, "Cursor") != "Hand" || kind is not ("DetailPage" or "DetailReport") ||
                string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(parameter) || expression != expected ||
                enter is null || leave is null || !handlers.TryGetValue(enter, out var active) || !handlers.TryGetValue(leave, out var normal) ||
                !string.Equals(normal, background, StringComparison.OrdinalIgnoreCase) || hover is not null && hover != active) return source;
            if (kind == "DetailPage" && source.Document?.Root?.Elements("ReportPage").Count(page => GetString(page, "Name") == target) != 1)
                return source;
            used.Add(enter);
            used.Add(leave);
            hover = active;
            projected.Add(new XElement("ArtsReport.MatrixLink", new XAttribute("Role", role), new XAttribute("Kind", kind),
                new XAttribute("Target", target), new XAttribute("Parameter", parameter)));
            cell.Attributes().Where(a => a.Name.LocalName is "MouseEnterEvent" or "MouseLeaveEvent" or "Cursor" or
                "Hyperlink.Kind" or "Hyperlink.Expression" or "Hyperlink.DetailReportName" or "Hyperlink.DetailPageName" or "Hyperlink.ReportParameter").Remove();
        }
        if (used.Count != handlers.Count || hover is null) return source;
        projected.SetAttributeValue("ArtsReport.MatrixHover", hover);
        AttachMatrixProjectionContext(source, projected);
        return projected;
    }

    /// <summary>读取完整的悬停填充方法集合。只允许已知颜色、三通道颜色和不带斜纹的玻璃填充，变量必须引用当前事件发送者。</summary>
    /// <param name="body">单个报表类的全部成员。</param>
    /// <returns>方法名和安全背景的映射。有未消费的语句或重复名称时返回空。</returns>
    private static Dictionary<string, string>? ReadHoverHandlers(string body)
    {
        const string pattern = """
            \A\s*private\s+void\s+(?<method>\w+)\s*\(\s*object\s+(?<sender>\w+)\s*,\s*EventArgs\s+\w+\s*\)\s*\{\s*
            TableCell\s+(?<local>\w+)\s*=\s*(?<value>\w+)\s+as\s+TableCell\s*;\s*
            (?<target>\w+)\.Fill\s*=\s*new\s+(?<fill>GlassFill|SolidFill)\s*\(\s*Color\.
            (?:FromArgb\(\s*(?<rgb>\d+\s*,\s*\d+\s*,\s*\d+)\s*\)|(?<color>\w+))
            (?:\s*,\s*(?<blend>\d+(?:\.\d+)?)f\s*,\s*false)?\s*\)\s*;\s*
            (?<page>\w+)\.Page\.Refresh\(\)\s*;\s*\}
            """;
        var fills = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!string.IsNullOrWhiteSpace(body))
        {
            var match = Regex.Match(body, pattern, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
            var parts = match.Groups;
            if (!match.Success || parts["sender"].Value != parts["value"].Value || parts["local"].Value != parts["target"].Value ||
                parts["page"].Value != parts["target"].Value || parts["blend"].Success != (parts["fill"].Value == "GlassFill")) return null;
            string? color = NormalizeColor(parts["rgb"].Success ? parts["rgb"].Value : parts["color"].Value, null);
            if (color is not { Length: 7 } || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit)) return null;
            if (parts["blend"].Success)
            {
                if (!double.TryParse(parts["blend"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var blend) || blend is < 0 or > 1)
                    return null;
                color = MatrixGlassFill.Create(color, blend);
            }
            if (!fills.TryAdd(parts["method"].Value, color)) return null;
            body = body[match.Length..];
        }
        return fills;
    }

    /// <summary>只持久化预览角色和声明的目标，不保存当前数据或授权文件内容。</summary>
    private static void WriteMatrixLinks(XElement element, MatrixObject matrix)
    {
        element.SetAttributeValue("ArtsReport.MatrixHover", matrix.HoverBackground);
        foreach (var (role, link) in new[] { ("row", matrix.RowHeaderLink), ("column", matrix.ColumnHeaderLink), ("detail", matrix.DetailCellLink) })
        {
            if (link is null) continue;
            element.Add(new XElement("ArtsReport.MatrixLink", new XAttribute("Role", role), new XAttribute("Kind", link.Kind),
                new XAttribute("Target", link.DetailTarget ?? ""), new XAttribute("Parameter", link.DetailParameterName ?? "")));
        }
    }

    /// <summary>按受限的行头、列头及正文角色恢复明细配置。不解析文件路径，不允许任意 URL、重复角色或目标表达式。</summary>
    private static void ReadMatrixLinks(XElement element, MatrixObject matrix, ReportLoadOptions options)
    {
        matrix.HoverBackground = GetString(element, "ArtsReport.MatrixHover");
        foreach (var item in element.Elements("ArtsReport.MatrixLink"))
        {
            var role = GetString(item, "Role");
            var link = new ReportHyperlink
            {
                DetailTarget = GetString(item, "Target"), DetailParameterName = GetString(item, "Parameter"),
                Kind = GetString(item, "Kind") switch
                {
                    "DetailPage" => ReportHyperlinkKind.DetailPage, "DetailReport" => ReportHyperlinkKind.DetailReport, _ => ReportHyperlinkKind.None,
                },
            };
            if (link.Kind == ReportHyperlinkKind.None || string.IsNullOrWhiteSpace(link.DetailTarget) ||
                item.HasElements || item.Attributes().Any(a => a.Name.LocalName is not ("Role" or "Kind" or "Target" or "Parameter")))
                ReportUnsupported(item, options, "FRX_MATRIX_LINK_UNSUPPORTED", "矩阵明细仅支持静态目标页和已显式选择的附属模板。");
            else if (role == "row" && matrix.RowHeaderLink is null) matrix.RowHeaderLink = link;
            else if (role == "column" && matrix.ColumnHeaderLink is null) matrix.ColumnHeaderLink = link;
            else if (role == "detail" && matrix.DetailCellLink is null) matrix.DetailCellLink = link;
            else ReportUnsupported(item, options, "FRX_MATRIX_LINK_UNSUPPORTED", "矩阵明细角色重复或未知。");
        }
    }
}

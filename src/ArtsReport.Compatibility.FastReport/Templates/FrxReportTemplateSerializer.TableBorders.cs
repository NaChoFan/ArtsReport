using System.Xml.Linq;
using System.Xml;
using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private static readonly string[] TableBorderSideNames = ["Left", "Top", "Right", "Bottom"];

    /// <summary>原生四边各有默认黑色/1px；产品覆盖标记则恢复原来的可空继承意图。</summary>
    private static ReportBorderSides? ReadTableCellBorderSides(XElement cell)
    {
        if (!cell.Attributes().Any(attribute => TableBorderSideNames.Any(side => attribute.Name.LocalName.StartsWith($"Border.{side}Line.", StringComparison.Ordinal)))) return null;
        string[]? keys = cell.Attribute("ArtsReport.BorderSideOverrides")?.Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (keys?.Any(key => !TableBorderSideNames.Any(side => key == side + ".Color" || key == side + ".Width" || key == side + ".Style")) == true)
            throw BorderReadError(cell, "ArtsReport.BorderSideOverrides", "单元格逐边覆盖标记包含未知字段。");
        string color = ReadBorderColor(cell, "Border.Color", "#000000");
        double width = ReadBorderWidth(cell, "Border.Width", 1);
        ReportBorderStyle style = ReadBorderStyle(cell, "Border.Style") ?? ReportBorderStyle.Solid;
        ReportBorderSide? Read(string side)
        {
            bool readColor = keys is null || keys.Contains(side + ".Color"), readWidth = keys is null || keys.Contains(side + ".Width");
            bool readStyle = keys is null || keys.Contains(side + ".Style");
            if (!readColor && !readWidth && !readStyle) return null;
            var result = new ReportBorderSide
            {
                Color = readColor ? ReadBorderColor(cell, $"Border.{side}Line.Color", color) : null,
                Width = readWidth ? ReadBorderWidth(cell, $"Border.{side}Line.Width", width) : null,
                Style = readStyle ? ReadBorderStyle(cell, $"Border.{side}Line.Style") ?? style : null,
            };
            if (result.GetValidationError() is string error) throw new ReportTemplateSerializationException(error);
            return result;
        }
        return new() { Left = Read("Left"), Top = Read("Top"), Right = Read("Right"), Bottom = Read("Bottom") };
    }

    /// <summary>只接受具名样式，未知值/整数不能静默降成Solid；宽松模式也不丢弃未知声明。</summary>
    private static ReportBorderStyle? ReadBorderStyle(XElement cell, string attribute)
    {
        if (cell.Attribute(attribute) is not { } value) return null;
        if (!Enum.TryParse(value.Value, true, out ReportBorderStyle style) || !Enum.IsDefined(style)
            || !Enum.GetNames<ReportBorderStyle>().Any(name => name.Equals(value.Value, StringComparison.OrdinalIgnoreCase)))
            throw BorderReadError(cell, attribute, "边线样式必须为已定义的具名样式，不能省略或使用整数。");
        return style;
    }

    /// <summary>新增兼容字段严格解析，不能沿用旧通用数字读取的非法文本回退行为。</summary>
    private static double ReadBorderWidth(XElement cell, string attribute, double fallback)
    {
        if (cell.Attribute(attribute) is not { } value) return fallback;
        if (!double.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double width) || !double.IsFinite(width) || width < 0)
            throw BorderReadError(cell, attribute, "单边线宽必须为非负有限像素数值。");
        return width;
    }

    private static string ReadBorderColor(XElement cell, string attribute, string fallback)
    {
        if (cell.Attribute(attribute) is not { } value) return fallback;
        string? color = NormalizeColor(value.Value, null);
        if (color is null || new ReportBorderSide { Color = color }.GetValidationError() is not null)
            throw BorderReadError(cell, attribute, "单边颜色必须能转换为不透明六位#RRGGBB。");
        return color;
    }

    private static ReportTemplateSerializationException BorderReadError(XElement cell, string attribute, string message)
    {
        string path = string.Join("/", cell.AncestorsAndSelf().Reverse().Select(element => element.Name.LocalName + (element.Attribute("Name") is { } name ? $"[{name.Value}]" : "")));
        IXmlLineInfo location = cell.Attribute(attribute) is { } value ? value : cell;
        return new($"FRX_TABLE_CELL_BORDER_INVALID：{path}/@{attribute}（第{location.LineNumber}行，第{location.LinePosition}列）。{message}");
    }

    /// <summary>原生端写四边有效实线参数，产品标记额外保存哪些字段原来是明确覆盖，避免回读丢失继承意图。</summary>
    private static void WriteTableCellBorderSides(XElement target, TableCell cell, TableObject? table)
    {
        if (cell.BorderStyle is { } style && !Enum.IsDefined(style))
            throw new ReportTemplateSerializationException("单元格边线样式必须为已定义的具名样式。");
        if (cell.BorderSides is not { } sides) return;
        if (sides.GetValidationError() is string error) throw new ReportTemplateSerializationException(error);
        List<string> keys = [];
        foreach ((string name, ReportBorderLines line) in new[] { ("Left", ReportBorderLines.Left), ("Top", ReportBorderLines.Top), ("Right", ReportBorderLines.Right), ("Bottom", ReportBorderLines.Bottom) })
        {
            var side = sides.GetSide(line);
            if (!string.IsNullOrWhiteSpace(table?.StyleName) && ((side?.Color is null && cell.BorderColor is null) || (side?.Width is null && cell.BorderWidth is null)))
                throw new ReportTemplateSerializationException("逐边覆盖仍依赖命名表格样式时，FRX输出暂不能确定原生四边参数；请显式提供颜色和宽度，或使用JSON/XML保留继承。 原模板未修改。");
            if (side?.Color is not null) keys.Add(name + ".Color");
            if (side?.Width is not null) keys.Add(name + ".Width");
            if (side?.Style is not null) keys.Add(name + ".Style");
            target.SetAttributeValue($"Border.{name}Line.Color", side?.Color ?? cell.BorderColor ?? table?.BorderColor ?? "#000000");
            target.SetAttributeValue($"Border.{name}Line.Width", FormatNumber(side?.Width ?? cell.BorderWidth ?? table?.BorderWidth ?? 1));
            target.SetAttributeValue($"Border.{name}Line.Style", side?.Style ?? cell.BorderStyle ?? ReportBorderStyle.Solid);
        }
        target.SetAttributeValue("ArtsReport.BorderSideOverrides", string.Join(',', keys));
    }
}

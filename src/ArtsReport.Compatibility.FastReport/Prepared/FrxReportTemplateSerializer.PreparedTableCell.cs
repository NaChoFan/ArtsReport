using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport.Prepared;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    private static readonly string[] PreparedCellNullable = ["Bold", "Italic", "BorderLines", "BorderColor", "BorderWidth", "BorderStyle"];

    private static bool IsPreparedCellBorder(string name) => name is "Border.Style" or "ArtsReport.BorderSideOverrides" || TableBorderSideNames.Any(side => name == $"Border.{side}Line.Color" || name == $"Border.{side}Line.Width" || name == $"Border.{side}Line.Style");

    /// <summary>表格格与普通文字共享严格解码/类型元数据，仅适配表格能表达的外观，超出能力明确拒绝。</summary>
    private static TableLayoutCell RestorePreparedTableCell(FpxPreparedXmlNode node)
    {
        var allowed = PreparedTextAttributes.Except(FpxInteractionMetadata.Attributes).Concat(PreparedTextFlowAttributes).Concat(new[] { "ColSpan", "RowSpan", "CellDuplicates", "Border.Style", "ArtsReport.BorderSideOverrides" })
            .Concat(TableBorderSideNames.SelectMany(side => new[] { $"Border.{side}Line.Color", $"Border.{side}Line.Width", $"Border.{side}Line.Style" }))
            .Concat(PreparedCellNullable.Select(name => "ArtsReport.Cell" + name + "Null")).ToHashSet(StringComparer.Ordinal);
        FpxValues.Attributes(node, allowed);
        int columns = PreparedInteger(node, "ColSpan", 1), rows = PreparedInteger(node, "RowSpan", 1);
        if (columns < 1 || rows < 1) throw FpxDiagnostics.At("FPX单元格跨度须为正整数", node);
        var attributes = node.Attributes.Where(pair => pair.Key.LocalName is not ("ColSpan" or "RowSpan" or "CellDuplicates") && !IsPreparedCellBorder(pair.Key.LocalName) && !pair.Key.LocalName.StartsWith("ArtsReport.Cell", StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value);
        if (!attributes.ContainsKey("Padding")) attributes.Add("Padding", "2,1,2,1");
        var textNode = new FpxPreparedXmlNode(nameof(TextObject), attributes, node.Text, node.Children, node.SourcePrototype, node.RuntimeElement);
        LayoutComponent appearance = RestorePreparedText(textNode, 0, 0); var text = (TextLayoutContent)appearance.Content!;
        if (!appearance.IsVisible || text.Angle != 0 || text.LineHeight != 0 || text.FixedLineHeight != 0 || text.Trimming != TextTrimming.None || text.UseFontMetricsLineHeight)
            throw FpxDiagnostics.At("FPX单元格隐藏/旋转/行高/截断外观尚未恢复", node);
        XElement original = new("TableCell", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        TableLayoutCell result = new() { Text = text.Text, ColumnSpan = columns, RowSpan = rows, FontFamily = appearance.FontFamily, FontSize = appearance.FontSize,
            Foreground = appearance.Foreground, Background = appearance.Background, Bold = appearance.Bold, Italic = appearance.Italic, BorderLines = appearance.BorderLines,
            BorderColor = appearance.BorderColor, BorderWidth = appearance.BorderWidth, WordWrap = text.WordWrap, Padding = text.Padding, CanBreak = appearance.CanBreak,
            HorizontalAlignment = text.HorizontalAlignment, VerticalAlignment = text.VerticalAlignment, PreserveText = text.PreserveText, NumericValue = text.NumericValue,
            DateTimeValue = text.DateTimeValue, TimeSpanValue = text.TimeSpanValue, FormatString = appearance.FormatString };
        try { result.BorderStyle = ReadBorderStyle(original, "Border.Style"); result.BorderSides = ReadTableCellBorderSides(original); }
        catch (ReportTemplateSerializationException error) { throw FpxDiagnostics.At("FPX单元格逐边属性无效", node, error); }
        if (result.BorderStyle is not (null or ReportBorderStyle.Solid) || new[] { ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom }
            .Any(side => result.BorderSides?.GetSide(side)?.Style is not (null or ReportBorderStyle.Solid))) throw FpxDiagnostics.At("FPX表格非实线边框尚未贯通绘制端", node);
        if (FpxValues.Boolean(node, "ArtsReport.CellBoldNull", false)) result.Bold = null;
        if (FpxValues.Boolean(node, "ArtsReport.CellItalicNull", false)) result.Italic = null;
        if (FpxValues.Boolean(node, "ArtsReport.CellBorderLinesNull", false)) result.BorderLines = null;
        if (FpxValues.Boolean(node, "ArtsReport.CellBorderColorNull", false)) result.BorderColor = null;
        if (FpxValues.Boolean(node, "ArtsReport.CellBorderWidthNull", false)) result.BorderWidth = null;
        if (FpxValues.Boolean(node, "ArtsReport.CellBorderStyleNull", false)) result.BorderStyle = null;
        return result;
    }

    /// <summary>原生投影写确定样式，产品null标记另外保留可空意图；不格式化显示值，也不重新执行格表达式。</summary>
    private static XElement CreatePreparedTableCell(TableLayoutCell cell, LayoutComponent parent)
    {
        LayoutComponent component = new() { ComponentKind = nameof(TextObject), FontFamily = cell.FontFamily ?? parent.FontFamily, FontSize = cell.FontSize ?? parent.FontSize,
            Foreground = cell.Foreground ?? parent.Foreground, Background = cell.Background ?? parent.Background, Bold = cell.Bold ?? parent.Bold, Italic = cell.Italic ?? parent.Italic,
            BorderLines = cell.BorderLines ?? ReportBorderLines.All, BorderColor = cell.BorderColor ?? parent.BorderColor, BorderWidth = cell.BorderWidth ?? parent.BorderWidth,
            FormatString = cell.FormatString, CanBreak = cell.CanBreak, Content = new TextLayoutContent { Text = cell.Text, WordWrap = cell.WordWrap, Padding = cell.Padding,
                HorizontalAlignment = cell.HorizontalAlignment, VerticalAlignment = cell.VerticalAlignment, PreserveText = cell.PreserveText, NumericValue = cell.NumericValue,
                DateTimeValue = cell.DateTimeValue, TimeSpanValue = cell.TimeSpanValue } };
        XElement result = CreatePreparedTextElement(component, new(0, 0, 0, 0)); result.Name = "TableCell";
        result.SetAttributeValue("ColSpan", cell.ColumnSpan); result.SetAttributeValue("RowSpan", cell.RowSpan);
        result.SetAttributeValue("ArtsReport.FontFamilyNull", cell.FontFamily is null); result.SetAttributeValue("ArtsReport.FontSizeNull", cell.FontSize is null);
        result.SetAttributeValue("ArtsReport.ForegroundNull", cell.Foreground is null); result.SetAttributeValue("ArtsReport.BackgroundNull", cell.Background is null);
        foreach (var nullable in new[] { ("Bold", cell.Bold is null), ("Italic", cell.Italic is null), ("BorderLines", cell.BorderLines is null), ("BorderColor", cell.BorderColor is null), ("BorderWidth", cell.BorderWidth is null), ("BorderStyle", cell.BorderStyle is null) })
            result.SetAttributeValue("ArtsReport.Cell" + nullable.Item1 + "Null", nullable.Item2);
        if (cell.BorderStyle is { } style) result.SetAttributeValue("Border.Style", style);
        TableCell borders = new() { BorderSides = cell.BorderSides, BorderStyle = cell.BorderStyle, BorderColor = component.BorderColor, BorderWidth = component.BorderWidth };
        WriteTableCellBorderSides(result, borders, null);
        if (cell.BorderSides is { } sides)
            foreach ((string name, ReportBorderLines line) in new[] { ("Left", ReportBorderLines.Left), ("Top", ReportBorderLines.Top), ("Right", ReportBorderLines.Right), ("Bottom", ReportBorderLines.Bottom) })
                result.SetAttributeValue($"Border.{name}Line.Width", FpxPreparedLayoutWriter.A("Width", sides.GetSide(line)?.Width ?? component.BorderWidth).Value);
        return result;
    }
}

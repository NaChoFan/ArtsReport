using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    // 只接受当前已显式映射的外观；未知属性不能被模板导入器的缺省容错静默吞掉。
    private static readonly HashSet<string> PreparedTextAttributes = new HashSet<string>(StringComparer.Ordinal)
    { "Name", "Alias", "Left", "Top", "Width", "Height", "Visible", "Font", "Text", "TextFill", "Fill", "Border.Lines", "Border.Color", "Border.Width",
        "HorzAlign", "VertAlign", "WordWrap", "Angle", "Trimming", "LineHeight", "Padding" }.Concat(FpxSnapshotMetadata.TextAttributes).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> PreparedTextFlowAttributes = new(StringComparer.Ordinal)
    { "AllowExpressions", "Brackets", "HideZeros", "HideValue", "NullValue", "DataColumn", "CanGrow", "CanShrink", "CanBreak", "GrowToBottom",
        "AutoWidth", "AutoShrink", "AutoShrinkMinSize", "Duplicates", "ProcessAt", "ShiftMode", "Anchor", "Dock", "Restrictions" };

    internal static double PreparedMillimeters(double value) => FromFastReportUnits(value);

    /// <summary>复用正式FRX文字与外观解码，但不执行表达式/动态尺寸/隐藏规则，直接消费准备结果。</summary>
    internal static LayoutComponent RestorePreparedText(FpxPreparedXmlNode node, double left, double top)
    {
        FpxValues.Attributes(node, PreparedTextAttributes, PreparedTextFlowAttributes);
        if (node.Children.Count != 0 || node.SourcePrototype?.HasElements == true)
            throw FpxDiagnostics.At("FPX文本的复杂属性/子对象尚未恢复", node);
        foreach (string name in new[] { "Left", "Top", "Width", "Height", "Border.Width", "LineHeight" })
            _ = FpxValues.Number(node, name, 0, name is not ("Left" or "Top"));
        _ = FpxValues.Number(node, "Angle", 0);
        _ = FpxValues.Boolean(node, "Visible", true); _ = FpxValues.Boolean(node, "WordWrap", true);
        FpxValues.Choice(node, "HorzAlign", "Left", "Center", "Right");
        FpxValues.Choice(node, "VertAlign", "Top", "Center", "Bottom");
        FpxValues.Choice(node, "Trimming", Enum.GetNames<TextTrimming>());
        string? border = FpxValues.Text(node, "Border.Lines");
        if (border is not null && (!Enum.TryParse(border.Replace(';', ',').Replace('|', ','), true, out ReportBorderLines lines) ||
            (lines & ~ReportBorderLines.All) != 0))
            throw FpxDiagnostics.At("FPX边框枚举无效", node);
        ValidatePreparedFont(node);
        XElement element = new("TextObject", node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        element.SetAttributeValue("AllowExpressions", false);
        element.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? "0"); element.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? "0");
        try
        {
            TextObject text = MapText(element, new ReportLoadOptions { RejectUnsupportedContent = true });
            ReportPadding padding = text.Padding!;
            // 留白也受准备页几何范围约束；不能让一个合法有限但极大的输入在栅格器中溢出成无穷浮点坐标。
            if (new[] { padding.Left, padding.Top, padding.Right, padding.Bottom }.Any(value => value > PreparedMillimeters(1_000_000)))
                throw FpxDiagnostics.At("FPX文字留白超过恢复范围", node);
            LayoutComponent result = CreatePreparedAppearance(node, text, left, top);
            result.Content = new TextLayoutContent { Text = text.Text, PreserveText = true, WordWrap = text.WordWrap, HorizontalAlignment = text.HorizontalAlignment,
                    VerticalAlignment = text.VerticalAlignment, Angle = text.Angle, Trimming = text.Trimming, LineHeight = text.LineHeight, FixedLineHeight = text.FixedLineHeight,
                    Padding = padding };
            FpxSnapshotMetadata.Restore(node, result);
            return result;
        }
        catch (ReportTemplateSerializationException error) { throw FpxDiagnostics.At("FPX文本属性转换失败", node, error); }
    }

    /// <summary>文字和基础图形共享严格几何/外观恢复；模板对象只用于解码，不进入运行布局或表达式求值。</summary>
    private static LayoutComponent CreatePreparedAppearance(FpxPreparedXmlNode node, ReportComponent source, double left, double top)
    {
        bool textDefaults = node.TypeName == nameof(TextObject);
        foreach (string name in new[] { "Left", "Top", "Width", "Height", "Border.Width" })
            _ = FpxValues.Number(node, name, 0, name is not ("Left" or "Top"));
        ValidatePreparedFont(node);
        if (FpxValues.Text(node, "Border.Lines") is string border && (!Enum.TryParse(border.Replace(';', ',').Replace('|', ','), true, out ReportBorderLines lines) || (lines & ~ReportBorderLines.All) != 0))
            throw FpxDiagnostics.At("FPX边框枚举无效", node);
        return new() { SourceName = source.Name, ComponentKind = node.TypeName, IsVisible = FpxValues.Boolean(node, "Visible", true),
            CanBreak = FpxValues.Boolean(node, "CanBreak", false), GrowToBottom = FpxValues.Boolean(node, "GrowToBottom", false),
            Bounds = new(left + source.Left, top + source.Top, source.Width, source.Height),
            FontFamily = source.FontFamily ?? (textDefaults ? "Arial" : null), FontSize = source.FontSize ?? (textDefaults ? 10 : null), Bold = source.Bold ?? false, Italic = source.Italic ?? false,
            Foreground = PreparedColor(node, "TextFill", textDefaults ? "#000000" : null), Background = PreparedColor(node, "Fill", null),
            BorderLines = source.BorderLines, BorderColor = PreparedColor(node, "Border.Color", "#000000") ?? "#000000", BorderWidth = source.BorderWidth };
    }

    private static void ValidatePreparedFont(FpxPreparedXmlNode node)
    {
        string? font = FpxValues.Text(node, "Font");
        if (font is null) return;
        string[] parts = font.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0].Length == 0 || parts[0].Any(character => char.IsControl(character) || character is '\\' or '\'' or '"') ||
            !double.TryParse(parts[1].Replace("pt", "", StringComparison.OrdinalIgnoreCase), NumberStyles.Float, CultureInfo.InvariantCulture, out double size) ||
            !double.IsFinite(size) || size <= 0 || size > 10000 ||
            parts.Skip(2).SelectMany(part => part.Replace("style=", "", StringComparison.Ordinal).Split('|', StringSplitOptions.TrimEntries))
                .Any(part => part is not ("Bold" or "Italic" or "Regular")))
            throw FpxDiagnostics.At("FPX字体名称/字号或字形尚未支持", node);
    }

    internal static string? PreparedColor(FpxPreparedXmlNode node, string name, string? fallback)
    {
        string? original = FpxValues.Text(node, name);
        if (original is null) return fallback;
        if (original.Trim().Equals("Transparent", StringComparison.OrdinalIgnoreCase))
        {
            if (name != "Fill") throw FpxDiagnostics.At("FPX透明文字/边框尚未恢复", node);
            return null;
        }
        // 用null缺省复用原颜色解码：未知边框色不能先被ApplyInlineAppearance转换成黑色再伪装成合法色。
        string? normalized = NormalizeColor(original, null);
        string literal = original.Trim();
        if (literal.Contains('#') && (literal.Length != 7 || literal[0] != '#') || literal.Contains('[') || literal.Contains(']'))
            throw FpxDiagnostics.At("FPX颜色写法尚未支持：" + name, node);
        if (normalized is null || normalized.Length != 7 || normalized[0] != '#' || normalized.Skip(1).Any(character => !Uri.IsHexDigit(character)))
            throw FpxDiagnostics.At("FPX颜色尚未支持或格式无效：" + name, node);
        return normalized;
    }
}

using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    // 跨partial文件的字段初始化顺序不固定，延迟组合，避免依赖另一文件尚未赋值的字段。
    private static readonly Lazy<HashSet<string>> PrimitiveCommon = new(CreatePrimitiveCommonAttributes);

    private static HashSet<string> CreatePrimitiveCommonAttributes() => new HashSet<string>(StringComparer.Ordinal)
    { "Name", "Alias", "Left", "Top", "Width", "Height", "Visible", "Font", "TextFill", "Fill", "Border.Lines", "Border.Color", "Border.Width", "Border.Style" }
        .Concat(PreparedTextFlowAttributes).Concat(FpxSnapshotMetadata.ComponentAttributes).ToHashSet(StringComparer.Ordinal);

    internal static bool IsPreparedVisualType(string name) => name is "TextObject" or "ShapeObject" or "LineObject" or "CheckBoxObject" or "PictureObject" or "TableObject" or "TableResult" or "BarcodeObject" or nameof(DigitalSignatureObject);

    internal static LayoutComponent RestorePreparedVisual(FpxPreparedXmlNode node, double left, double top) => node.TypeName == "TextObject"
        ? RestorePreparedText(node, left, top) : RestorePreparedPrimitive(node, left, top);

    private static LayoutComponent RestorePreparedPrimitive(FpxPreparedXmlNode node, double left, double top)
    {
        string[] specific = node.TypeName switch
        {
            nameof(DigitalSignatureObject) => [],
            "ContainerObject" => ["ArtsReport.Container"],
            "ShapeObject" => ["Shape", "ArtsReport.StrokeWidth", "ArtsReport.ShapePoints", ..FpxSnapshotMetadata.ShapeColorAttributes],
            "LineObject" => ["Diagonal", "Reverse", "DashPattern", "StartCap.Style", "StartCap.Width", "StartCap.Height", "EndCap.Style", "EndCap.Width", "EndCap.Height", "ArtsReport.StrokeWidth", ..FpxSnapshotMetadata.LineColorAttributes],
            "CheckBoxObject" => ["Checked", "CheckedSymbol", "UncheckedSymbol", "CheckWidthRatio", "CheckColor", "Expression", "HideIfUnchecked", "Editable", "Text", "ArtsReport.CheckBoxText"],
            _ => throw FpxDiagnostics.At("FPX组件尚未恢复：" + node.TypeName, node),
        };
        FpxValues.Attributes(node, PrimitiveCommon.Value, specific.ToHashSet(StringComparer.Ordinal));
        if ((node.Children.Count != 0 && node.TypeName != nameof(ContainerObject)) || node.SourcePrototype?.HasElements == true) throw FpxDiagnostics.At("FPX基础图形复杂属性尚未恢复", node);
        FpxValues.Choice(node, "Border.Style", "Solid");
        XElement element = new(node.TypeName, node.Attributes.Select(pair => new XAttribute(pair.Key, pair.Value)));
        // 不套模板占位尺寸；准备对象未写出的尺寸就是0，不生成虚假可视区域。
        element.SetAttributeValue("Width", FpxValues.Text(node, "Width") ?? "0"); element.SetAttributeValue("Height", FpxValues.Text(node, "Height") ?? "0");
        ReportComponent source; object? content;
        switch (node.TypeName)
        {
            case nameof(DigitalSignatureObject):
                if (!string.IsNullOrWhiteSpace(node.Text)) throw FpxDiagnostics.At("待签名框不能包含签名内容", node);
                source = MapDigitalSignature(element);
                content = null;
                break;
            case nameof(ContainerObject):
                if (node.SourcePrototype is not null || !string.IsNullOrWhiteSpace(node.Text)
                    || !FpxValues.Boolean(node, "ArtsReport.Container", false))
                    throw FpxDiagnostics.At("FPX仅支持显式冻结的产品容器", node);
                var box = new ContainerObject();
                ApplyCommonProperties(box, element, nameof(ContainerObject), 0, 0);
                source = box;
                content = new ContainerLayoutContent();
                break;
            case "ShapeObject":
                FpxValues.Choice(node, "Shape", "Rectangle", "RoundRectangle", "RoundedRectangle", "Ellipse", "Triangle", "Diamond", "Polyline", "Polygon");
                if ((FpxValues.Text(node, "Shape") is "Polyline" or "Polygon") != (FpxValues.Text(node, "ArtsReport.ShapePoints") is not null))
                    throw FpxDiagnostics.At("FPX 形状类型与顶点表不匹配", node);
                ShapeObject shape = MapShape(element); shape.StrokeWidth = PreparedStroke(node); shape.StrokeColor = PreparedColor(node, "Border.Color", "#000000")!;
                shape.FillColor = PreparedColor(node, "Fill", null); source = shape; content = ReportPrimitiveContentFactory.CreateShape(shape); break;
            case "LineObject":
                _ = FpxValues.Boolean(node, "Diagonal", false); _ = FpxValues.Boolean(node, "Reverse", false);
                foreach (string prefix in new[] { "StartCap", "EndCap" })
                {
                    FpxValues.Choice(node, prefix + ".Style", Enum.GetNames<LineCapStyle>());
                    foreach (string dimension in new[] { ".Width", ".Height" })
                    {
                        double size = FpxValues.Number(node, prefix + dimension, 8, true);
                        if (size is < .1 or > 100) throw FpxDiagnostics.At("FPX线帽尺寸超出可恢复范围", node);
                    }
                }
                ValidatePreparedDash(node);
                LineObject line = MapLine(element); line.StrokeWidth = PreparedStroke(node); line.Color = PreparedColor(node, "Border.Color", "#000000")!;
                source = line; content = ReportPrimitiveContentFactory.CreateLine(line); break;
            default:
                _ = FpxValues.Boolean(node, "Checked", true); _ = FpxValues.Boolean(node, "HideIfUnchecked", false);
                if (FpxValues.Boolean(node, "Editable", false)) throw FpxDiagnostics.At("FPX交互式复选框尚未恢复", node);
                FpxValues.Choice(node, "CheckedSymbol", Enum.GetNames<CheckBoxCheckedSymbol>()); FpxValues.Choice(node, "UncheckedSymbol", Enum.GetNames<CheckBoxUncheckedSymbol>());
                double ratio = FpxValues.Number(node, "CheckWidthRatio", 1, true);
                if (ratio is < .2 or > 2) throw FpxDiagnostics.At("FPX复选框笔画倍率超出可恢复范围", node);
                CheckBoxObject check = MapCheckBox(element); check.CheckColor = PreparedColor(node, "CheckColor", "#000000")!;
                check.Text = FpxValues.Text(node, "ArtsReport.CheckBoxText") ?? FpxValues.Text(node, "Text") ?? "";
                source = check; content = ReportPrimitiveContentFactory.CreateCheckBox(check, check.IsChecked); break;
        }
        LayoutComponent result = CreatePreparedAppearance(node, source, left, top); result.Content = content;
        // 原生形状Fill仅填形状本身，不顺手在其包围矩形再铺一次底色；产品额外底色由显式元数据恢复。
        if (node.TypeName == "ShapeObject") result.Background = null;
        FpxSnapshotMetadata.RestoreComponent(node, result); return result;
    }

    private static double PreparedStroke(FpxPreparedXmlNode node)
    {
        double pixels = FpxValues.Number(node, "Border.Width", 1, true);
        double points = ReportUnitConverter.PixelsToPoints(pixels);
        if (points < .1) throw FpxDiagnostics.At("FPX零宽或过细笔画尚未恢复", node);
        double exact = FpxValues.Number(node, "ArtsReport.StrokeWidth", points, true);
        if (exact < .1) throw FpxDiagnostics.At("FPX专用笔画元数据无效", node);
        return exact;
    }

    private static void ValidatePreparedDash(FpxPreparedXmlNode node)
    {
        if (FpxValues.Text(node, "DashPattern") is not string value || string.IsNullOrWhiteSpace(value)) return;
        string[] parts = value.Split([',', ';', ' '], 66, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 64) throw FpxDiagnostics.At("FPX虚线节奏过长", node);
        List<double> numbers = [];
        foreach (string part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number) || number is < .1 or > 100)
                throw FpxDiagnostics.At("FPX虚线节奏无效或超出可恢复范围", node);
            numbers.Add(number);
        }
        if (numbers.Count > 32 && !numbers.SequenceEqual(LineDashPattern.Normalize(numbers))) throw FpxDiagnostics.At("FPX虚线节奏过长", node);
    }

    internal static XElement CreatePreparedVisualElement(LayoutComponent component, LayoutRectangle band, FpxPictureWriteResources resources, FpxReadBudget budget, int depth = 5)
    {
        if (component.ComponentKind == nameof(TextObject)) return CreatePreparedTextElement(component, band);
        if (component.ComponentKind == nameof(PictureObject)) return CreatePreparedPictureElement(component, band, resources);
        if (component.ComponentKind == nameof(BarcodeObject)) return CreatePreparedBarcodeElement(component, band, budget);
        if (component.ComponentKind is nameof(TableObject) or nameof(MatrixObject)) return CreatePreparedTableElement(component, band, budget);
        XElement element;
        switch (component.Content)
        {
            case null when component.ComponentKind == nameof(DigitalSignatureObject):
                element = new XElement(nameof(DigitalSignatureObject));
                break;
            case ContainerLayoutContent box when component.ComponentKind == nameof(ContainerObject):
                element = new(nameof(ContainerObject), new XAttribute("ArtsReport.Container", true),
                    new XAttribute("Fill", component.Background ?? "Transparent"),
                    new XAttribute("Border.Color", component.BorderColor ?? "#000000"),
                    FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth));
                // 子对象已经在容器局部坐标系中，不能重复减去上级坐标。下降前限制深度，拒绝循环引用。
                if (depth >= 60) throw new InvalidDataException("FPX容器嵌套超过限制。");
                foreach (var item in box.Components)
                {
                    var child = CreatePreparedVisualElement(item, new LayoutRectangle(0, 0, 0, 0), resources, budget, depth + 1);
                    FpxPreparedLayoutWriter.Count(child, depth + 1, budget);
                    element.Add(child);
                }
                break;
            case ShapeLayoutContent shape when component.ComponentKind == nameof(ShapeObject):
                element = new("ShapeObject", new XAttribute("Shape", MapShapeName(shape.Kind)), new XAttribute("Fill", shape.FillColor ?? "Transparent"),
                    new XAttribute("Border.Color", shape.StrokeColor), FpxPreparedLayoutWriter.A("Border.Width", ReportUnitConverter.PointsToPixels(shape.StrokeWidth)), FpxPreparedLayoutWriter.A("ArtsReport.StrokeWidth", shape.StrokeWidth));
                if (shape.Kind is ShapeKind.Polyline or ShapeKind.Polygon)
                {
                    ShapeGeometry.Validate(shape.Kind, shape.Points);
                    element.SetAttributeValue("ArtsReport.ShapePoints", FormatVertices(shape.Points, 100, 100));
                }
                break;
            case LineLayoutContent line when component.ComponentKind == nameof(LineObject):
                element = CreateLineElement(new() { Color = line.Color, StrokeWidth = line.StrokeWidth, Diagonal = line.Diagonal, Reverse = line.Reverse,
                    StartCap = line.StartCap, EndCap = line.EndCap, DashPattern = line.DashPattern.ToList() }, prepared: true);
                element.Add(FpxPreparedLayoutWriter.A("ArtsReport.StrokeWidth", line.StrokeWidth));
                element.SetAttributeValue("DashPattern", string.Join(", ", line.DashPattern.Select(value => FpxPreparedLayoutWriter.A("DashPattern", value).Value)));
                WriteCap(element, "StartCap", line.StartCap); WriteCap(element, "EndCap", line.EndCap); break;
            case CheckBoxLayoutContent check when component.ComponentKind == nameof(CheckBoxObject):
                element = CreateCheckBoxElement(new() { IsChecked = check.IsChecked, CheckColor = check.CheckColor, CheckedSymbol = check.CheckedSymbol, UncheckedSymbol = check.UncheckedSymbol, CheckWidthRatio = check.CheckWidthRatio }, null);
                element.Attribute("Text")?.Remove(); element.Attribute("DataColumn")?.Remove();
                element.SetAttributeValue("ArtsReport.CheckBoxText", check.Text);
                element.SetAttributeValue("CheckWidthRatio", FpxPreparedLayoutWriter.A("CheckWidthRatio", check.CheckWidthRatio).Value);
                element.SetAttributeValue("Fill", component.Background ?? "Transparent"); element.SetAttributeValue("Border.Color", component.BorderColor);
                element.Add(FpxPreparedLayoutWriter.A("Border.Width", component.BorderWidth)); break;
            default: throw new InvalidDataException("FPX组件尚未支持写出：" + component.ComponentKind);
        }
        WritePreparedFrame(element, component, band); FpxSnapshotMetadata.WriteComponent(element, component); return element;
    }

    private static void WritePreparedFrame(XElement element, LayoutComponent component, LayoutRectangle band)
    {
        element.SetAttributeValue("Name", component.SourceName); element.SetAttributeValue("Visible", component.IsVisible);
        element.SetAttributeValue("CanBreak", component.CanBreak); element.SetAttributeValue("GrowToBottom", component.GrowToBottom);
        foreach (var item in new[] { ("Left", (component.Bounds.Left - band.Left) * 3.78), ("Top", (component.Bounds.Top - band.Top) * 3.78), ("Width", component.Bounds.Width * 3.78), ("Height", component.Bounds.Height * 3.78) })
            element.SetAttributeValue(item.Item1, FpxPreparedLayoutWriter.A(item.Item1, item.Item2).Value);
        element.SetAttributeValue("Font", FormatComponentFont(new TextObject { FontFamily = component.FontFamily, FontSize = component.FontSize, Bold = component.Bold, Italic = component.Italic }));
        element.SetAttributeValue("TextFill", component.Foreground ?? "#000000"); element.SetAttributeValue("Border.Lines", component.BorderLines.ToString());
    }

    private static void WriteCap(XElement element, string prefix, LineCapSettings cap)
    {
        element.SetAttributeValue(prefix + ".Width", FpxPreparedLayoutWriter.A(prefix, cap.Width).Value);
        element.SetAttributeValue(prefix + ".Height", FpxPreparedLayoutWriter.A(prefix, cap.Height).Value);
    }
}

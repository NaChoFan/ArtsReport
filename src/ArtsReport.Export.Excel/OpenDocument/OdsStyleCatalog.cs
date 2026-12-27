using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>为整个ODS工作簿登记去重的原生样式，统一处理单位、继承及显式false覆盖。</summary>
internal sealed class OdsStyleCatalog
{
    private readonly Dictionary<string, string> _indices = new(StringComparer.Ordinal);
    private readonly List<XElement> _elements = [];
    private readonly Dictionary<string, (OdsTemporalValueKind Kind, OdsTemporalValuePlan? Plan, bool HasText)> _temporalCellStyles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _temporalFallbackStyles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (OdsDataFormat Format, OdsTemporalValueKind Kind)> _dataFormats = new(StringComparer.Ordinal);
    private readonly HashSet<string> _commonCellStyles = new(StringComparer.Ordinal);

    /// <summary>获取内容部件中单元格、行列及字符自动样式的独立副本；应在物化所有表格后读取。</summary>
    internal IEnumerable<XElement> Elements => _elements.Where(element => element.Name.Namespace != Number && !_commonCellStyles.Contains(element.Attribute(Style + "name")!.Value)).Select(element => new XElement(element));

    /// <summary>获取公共数据及条件目标格样式副本；映射目标按ODF19.466不能处于自动样式，统一写入styles.xml。</summary>
    internal IEnumerable<XElement> CommonElements => _elements.Where(element => element.Name.Namespace == Number || _commonCellStyles.Contains(element.Attribute(Style + "name")!.Value)).Select(element => new XElement(element));

    /// <summary>登记原生图片颜色、整体opacity及可选裁剪，跨表复用相同定义，不按位置或资源重复样式。</summary>
    /// <param name="clip">相对原图毫米的裁剪量；null表示完整图片。</param>
    /// <param name="grayscale">是否仅以强度显示；false显式恢复标准颜色模式。</param>
    /// <param name="transparency">已经验证的有限0..1整体透明度，转换为0..100%的图片不透明度。</param>
    /// <returns>graphic族自动样式的实际名称。</returns>
    internal string Image(OdsImageClip? clip, bool grayscale, double transparency) => Register(new(Style + "style", new XAttribute(Style + "family", "graphic"),
        new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"), new XAttribute(Draw + "fill", "none"),
            new XAttribute(Draw + "color-mode", grayscale ? "greyscale" : "standard"), new XAttribute(Draw + "image-opacity", N((1 - transparency) * 100) + "%"),
            clip is null ? null : new XAttribute(Fo + "clip", clip.Shape))), "gr");

    /// <summary>条码模块和组件实体底色共用原生实填，ARGB拆为RGB及独立填色opacity，零alpha仍保留原RGB。</summary>
    /// <param name="foreground">已验证填色，可空模块前景默认黑色；模块文字前景仍由上层限制为不透明。</param>
    /// <returns>无边线的graphic样式。</returns>
    internal string BarcodeBar(string? foreground)
    {
        SKColor color = SKColor.Parse(foreground ?? "#000000");
        return Register(new(Style + "style", new XAttribute(Style + "family", "graphic"),
            new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"), new XAttribute(Draw + "fill", "solid"),
                new XAttribute(Draw + "fill-color", Color(color.WithAlpha(255).ToString(), "#000000")),
                new XAttribute(Draw + "opacity", N(color.Alpha / 255d * 100) + "%"))), "gr");
    }

    /// <summary>登记条码普通边框，ARGB拆为RGB与描边opacity，使用毫米宽度、无填色和平端，不影响说明样式。</summary>
    /// <param name="stroke">共享几何生成的物理毫米实线。</param>
    /// <returns>跨表复用的graphic样式。</returns>
    internal string BarcodeBorder(TableBorderStroke stroke)
    {
        SKColor color = SKColor.Parse(stroke.Color);
        return Register(new(Style + "style", new XAttribute(Style + "family", "graphic"),
            new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", "none"), new XAttribute(Draw + "stroke", "solid"),
                new XAttribute(Svg + "stroke-color", Color(color.WithAlpha(255).ToString(), "#000000")), new XAttribute(Svg + "stroke-width", N(stroke.Width) + "mm"),
                new XAttribute(Svg + "stroke-opacity", N(color.Alpha / 255d * 100) + "%"), new XAttribute(Svg + "stroke-linecap", "butt"))), "gr");
    }

    /// <summary>登记形状专用填色和描边；两种alpha分别输出，线宽使用形状既有的磅语义。</summary>
    /// <param name="shape">已验证种类和颜色；null填色表示不填充。</param>
    /// <param name="points">已规范并按XML精度量化的正磅线宽。</param>
    /// <returns>跨种类、位置和工作表复用的图形样式。</returns>
    internal string Shape(ShapeLayoutContent shape, double points)
    {
        XElement properties = StrokeProperties(shape.StrokeColor, points);
        properties.Add(new XAttribute(Draw + "fill", shape.FillColor is null ? "none" : "solid"));
        if (shape.FillColor is not null)
        {
            SKColor fill = SKColor.Parse(shape.FillColor);
            properties.Add(new XAttribute(Draw + "fill-color", Color(fill.WithAlpha(255).ToString(), "#000000")),
                new XAttribute(Draw + "opacity", N(fill.Alpha / 255d * 100) + "%"));
        }
        return Register(new(Style + "style", new XAttribute(Style + "family", "graphic"), properties), "gr");
    }

    /// <summary>登记直线、虚线段和两端轮廓的无填色磅笔画，复用形状已有属性及样式去重。</summary>
    /// <param name="color">已验证的笔画RGB或ARGB。</param><param name="points">规范后的磅线宽。</param>
    /// <returns>跨工作表、端点装饰及相同无填色形状复用的样式名称。</returns>
    internal string LineStroke(string color, double points)
    {
        XElement properties = StrokeProperties(color, points); properties.Add(new XAttribute(Draw + "fill", "none"));
        return Register(new(Style + "style", new XAttribute(Style + "family", "graphic"), properties), "gr");
    }

    /// <summary>集中生成专用磅笔画的共同属性，保持原形状属性顺序和RGB/alpha拆分规则。</summary>
    /// <param name="value">上层已经验证的颜色。</param>
    /// <param name="points">已经规范的磅宽。</param>
    /// <returns>尚未添加填色的独立图形属性。</returns>
    private static XElement StrokeProperties(string value, double points)
    {
        SKColor stroke = SKColor.Parse(value);
        return new(Style + "graphic-properties", new XAttribute(Draw + "stroke", "solid"),
            new XAttribute(Svg + "stroke-color", Color(stroke.WithAlpha(255).ToString(), "#000000")),
            new XAttribute(Svg + "stroke-width", N(points) + "pt"), new XAttribute(Svg + "stroke-opacity", N(stroke.Alpha / 255d * 100) + "%"),
            new XAttribute(Draw + "stroke-linejoin", "miter"), new XAttribute(Svg + "stroke-linecap", "butt"));
    }

    /// <summary>条码说明/诊断复用现有字体解析及固定裁剪框，不让客户端自动增高改变模块视口。</summary>
    /// <param name="component">已准备的字体与前景。</param>
    /// <param name="centered">说明居中，诊断左对齐。</param>
    /// <returns>含段落及字体属性的graphic样式。</returns>
    internal string BarcodeText(LayoutComponent component, bool centered) => Register(new(Style + "style", new XAttribute(Style + "family", "graphic"),
        new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"), new XAttribute(Draw + "fill", "none"),
            new XAttribute(Draw + "auto-grow-height", "false"), new XAttribute(Draw + "auto-grow-width", "false"), new XAttribute(Draw + "textarea-vertical-align", "top"),
            new XAttribute(Fo + "padding", "0mm"), new XAttribute(Fo + "wrap-option", "no-wrap"), new XAttribute(Style + "overflow-behavior", "clip")),
        new XElement(Style + "paragraph-properties", new XAttribute(Fo + "text-align", centered ? "center" : "left"), new XAttribute(Fo + "margin", "0mm")),
        Font(component.FontFamily, component.FontSize, component.Bold, component.Italic, component.Foreground)), "gr");

    /// <summary>登记实际原生列的毫米宽度，不以文字长度撑大布局。</summary>
    /// <param name="millimeters">正有限列宽；缺省布局回退为8mm。</param>
    /// <returns>原生列样式名称。</returns>
    internal string Column(double millimeters) => Register(new(Style + "style", new XAttribute(Style + "family", "table-column"),
        new XElement(Style + "table-column-properties", new XAttribute(Style + "column-width", N(Positive(millimeters, 8)) + "mm"))), "co");

    /// <summary>登记固定物理行高，禁止Calc按字体自动重算准备结果。</summary>
    /// <param name="millimeters">正有限行高；缺省布局回退为8mm。</param>
    /// <returns>原生行样式名称。</returns>
    internal string Row(double millimeters) => Register(new(Style + "style", new XAttribute(Style + "family", "table-row"),
        new XElement(Style + "table-row-properties", new XAttribute(Style + "row-height", N(Positive(millimeters, 8)) + "mm"),
            new XAttribute(Style + "use-optimal-row-height", "false"))), "ro");

    /// <summary>登记当前工作表对应的独立纸张布局引用。</summary>
    /// <param name="number">一基工作表序号。</param>
    /// <returns>表级样式名称。</returns>
    internal string Sheet(int number) => Register(new(Style + "style", new XAttribute(Style + "family", "table"),
        new XAttribute(Style + "master-page-name", $"Master{number}")), "ta");

    /// <summary>按正式共享继承规则登记单元格样式；表底色由原生格继承，留白以毫米直接写入。</summary>
    /// <param name="component">组件基础样式。</param>
    /// <param name="cell">可空表格单元格覆盖。</param>
    /// <param name="cellular">是否为逐字符格，强制居中并保留独立格框。</param>
    /// <returns>表格和文本共用的单元格样式名称。</returns>
    internal string Cell(LayoutComponent component, TableLayoutCell? cell = null, bool cellular = false)
    {
        LayoutComponent resolved = cell is null ? component : TableCellStyleResolver.Resolve(component, cell);
        TextLayoutContent? text = resolved.Content as TextLayoutContent;
        XElement properties = new(Style + "table-cell-properties",
            new XAttribute(Fo + "background-color", Color(cell?.Background ?? component.Background, "transparent")),
            new XAttribute(Fo + "wrap-option", (text?.WordWrap ?? true) ? "wrap" : "no-wrap"),
            new XAttribute(Style + "vertical-align", cellular ? "middle" : (text?.VerticalAlignment ?? TextVerticalAlignment.Top) switch
            { TextVerticalAlignment.Center => "middle", TextVerticalAlignment.Bottom => "bottom", _ => "top" }));
        foreach ((ReportBorderLines line, string side) in new[] { (ReportBorderLines.Left, "left"), (ReportBorderLines.Top, "top"), (ReportBorderLines.Right, "right"), (ReportBorderLines.Bottom, "bottom") })
        {
            bool visible; string color; double width;
            if (cell is not null)
            {
                ResolvedTableCellBorder border = TableCellBorderResolver.Resolve(component, cell, line);
                visible = border.Visible; color = border.Color; width = border.Width;
            }
            else { visible = cellular || resolved.BorderLines.HasFlag(line); color = resolved.BorderColor; width = resolved.BorderWidth; }
            properties.Add(new XAttribute(Fo + ("border-" + side), visible
                ? N(ReportBorderWidthConverter.ToPoints(width)) + "pt solid " + Color(color, "#000000") : "none"));
        }
        ReportPadding? padding = ReportPaddingGeometry.Copy(cell?.Padding ?? text?.Padding);
        foreach ((string side, double value) in new[] { ("left", padding?.Left ?? 0), ("top", padding?.Top ?? 0), ("right", padding?.Right ?? 0), ("bottom", padding?.Bottom ?? 0) })
            properties.Add(new XAttribute(Fo + ("padding-" + side), N(value) + "mm"));
        if (!cellular && text?.Angle is > 0 && double.IsFinite(text.Angle))
            properties.Add(new XAttribute(Style + "rotation-angle", ((int)Math.Round(text.Angle) % 360 + 360) % 360));
        XElement paragraph = new(Style + "paragraph-properties", new XAttribute(Fo + "text-align", cellular ? "center" : (text?.HorizontalAlignment ?? TextHorizontalAlignment.Left) switch
        { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "right", _ => "left" }));
        if (text?.FixedLineHeight is > 0 && double.IsFinite(text.FixedLineHeight))
            paragraph.Add(new XAttribute(Fo + "line-height", N(text.FixedLineHeight) + "mm"));
        else if (text?.LineHeight is > 0 && double.IsFinite(text.LineHeight))
            paragraph.Add(new XAttribute(Fo + "line-height", N(text.LineHeight * 100) + "%"));
        XElement definition = new(Style + "style", new XAttribute(Style + "family", "table-cell"), properties, paragraph,
            Font(resolved.FontFamily, resolved.FontSize, resolved.Bold, resolved.Italic, resolved.Foreground));
        string? format = cell?.FormatString ?? component.FormatString;
        OdsTemporalValueKind temporalKind = OdsTemporalValueKind.None;
        OdsTemporalValuePlan? temporalPlan = null; bool hasText = false;
        if (!string.IsNullOrWhiteSpace(format))
        {
            (OdsDataFormat data, temporalKind) = NumberFormat(format);
            temporalPlan = data.TemporalPlan; hasText = data.TextName is not null;
            definition.Add(new XAttribute(Style + "data-style-name", data.DefaultName));
            if (data.TextName is not null || data.NumericMaps.Count > 0) CellConditions(definition, data);
        }
        string name = Register(definition, "ce"); _temporalCellStyles[name] = (temporalKind, temporalPlan, hasText); return name;
    }

    /// <summary>按原数值选择已登记的编码语义，日期回退文字不能再次被原第四文字段附加前后缀。</summary>
    /// <param name="value">未转换的原值与准备显示。</param>
    /// <param name="name">本工作簿内的单元格样式名。</param>
    /// <returns>本次输出值及实际格样式名；不修改原布局。</returns>
    internal (OdsCellValue Value, string StyleName) ResolveValue(OdsCellValue value, string name)
    {
        var semantics = _temporalCellStyles.GetValueOrDefault(name); OdsTemporalValueKind kind = semantics.Kind;
        if (semantics.Plan is not null && !value.PreserveText && value.NumericValue is double number && double.IsFinite(number))
            kind = semantics.Plan.SelectKind(number);
        OdsCellValue resolved = OdsNumericTemporalValueResolver.Resolve(value, kind, semantics.Plan?.RequiresSerialPreservation ?? false);
        if (!semantics.HasText || !resolved.PreserveText || value.PreserveText) return (resolved, name);
        if (!_temporalFallbackStyles.TryGetValue(name, out string? fallback))
        {
            XElement definition = new(_elements.Single(element => element.Attribute(Style + "name")?.Value == name));
            definition.Attribute(Style + "name")!.Remove(); definition.Attribute(Style + "data-style-name")?.Remove(); definition.Elements(Style + "map").Remove();
            fallback = Register(definition, "ce"); _temporalFallbackStyles.Add(name, fallback);
        }
        return (resolved, fallback);
    }

    /// <summary>登记RTF实际显示片段的原生字符样式，支持字符底色、字体和下划线。</summary>
    /// <param name="run">分页快照中真实显示的片段。</param>
    /// <returns>可供text:span引用的样式名称。</returns>
    internal string Run(RichTextLayoutRun run)
    {
        XElement font = Font(run.FontFamily, run.FontSize, run.Bold, run.Italic, run.Foreground);
        // RTF快照中的null表示继承组件/单元格，不能把导出器默认字体写成显式字符覆盖。
        if (run.FontFamily is null) font.Attribute(Fo + "font-family")?.Remove();
        if (run.FontSize is null) font.Attribute(Fo + "font-size")?.Remove();
        if (run.Foreground is null) font.Attribute(Fo + "color")?.Remove();
        if (run.Background is not null) font.Add(new XAttribute(Fo + "background-color", Color(run.Background, "transparent")));
        if (run.Underline) font.Add(new XAttribute(Style + "text-underline-style", "solid"), new XAttribute(Style + "text-underline-type", "single"));
        return Register(new(Style + "style", new XAttribute(Style + "family", "text"), font), "tx");
    }

    /// <summary>统一登记日期/钟表/累计时长和已有十进制格式；未知复杂指令仍明确拒绝。</summary>
    /// <param name="format">现有布局中的目标格式代码。</param>
    /// <returns>原生数据样式名称及日期/时长含义。</returns>
    private (OdsDataFormat Format, OdsTemporalValueKind Kind) NumberFormat(string format)
    {
        if (_dataFormats.TryGetValue(format, out var cached)) return cached;
        (OdsDataFormat Format, OdsTemporalValueKind Kind) result;
        if (OdsDateTimeStyleConverter.Convert(format) is XElement temporal)
        {
            OdsTemporalValueKind kind = OdsDateTimeStyleConverter.ValueKind(temporal);
            result = (new(Register(temporal, "nu")), kind);
        }
        else
        {
            OdsDataFormat data = OdsNumericFormatConverter.Register(format, definition => Register(definition, "nu"))
                ?? throw new ReportRenderingException($"ODS自定义格式“{format}”尚未实现，不能静默忽略；后续格式阶段继续扩展。");
            result = (data, OdsTemporalValueKind.None);
        }
        _dataFormats.Add(format, result); return result;
    }

    /// <summary>为文字和混合单位登记可编辑类型/数值条件；所有目标从无映射的实际格复制，避免递归条件。</summary>
    /// <param name="definition">尚未命名的默认格定义；末尾追加条件映射。</param>
    /// <param name="data">已完整验证的数据格式引用，不根据当前格值选择单位。</param>
    private void CellConditions(XElement definition, OdsDataFormat data)
    {
        List<(string Condition, string Name)> rules = [];
        if (data.TextName is not null) rules.Add(("of:is-true-formula(ISTEXT([.A1]))", data.TextName));
        foreach (OdsCellFormatMap map in data.NumericMaps)
        {
            // 比较只来自有限value()语法。数据条件!=转成OpenFormula的<>，并禁止字符串被数值比较强制转换。
            string comparison = map.Condition.Replace("value()", "[.A1]", StringComparison.Ordinal).Replace("!=", "<>", StringComparison.Ordinal);
            rules.Add(("of:is-true-formula(AND(ISNUMBER([.A1]);" + comparison + "))", map.DataName));
        }
        List<XElement> mappings = [];
        foreach (var rule in rules)
        {
            XElement applied = new(definition); applied.SetAttributeValue(Style + "data-style-name", rule.Name);
            string name = Register(applied, "ce"); _commonCellStyles.Add(name);
            mappings.Add(new XElement(Style + "map", new XAttribute(Style + "condition", rule.Condition),
                new XAttribute(Style + "apply-style-name", name), new XAttribute(Style + "base-cell-address", "$Page1.$A$1")));
        }
        // 统一末尾追加，前面复制的公共目标不携带其他条件；相对[.A1]仍代表当前应用格。
        definition.Add(mappings);
    }

    /// <summary>生成统一字体属性，明确写出粗斜体false，避免命名样式意外继承。</summary>
    /// <param name="family">字体族，null回退为Arial。</param>
    /// <param name="size">物理磅字号，非法值回退10pt。</param>
    /// <param name="bold">最终粗体状态。</param>
    /// <param name="italic">最终斜体状态。</param>
    /// <param name="foreground">前景颜色。</param>
    /// <returns>原生字体属性元素。</returns>
    private static XElement Font(string? family, double? size, bool bold, bool italic, string? foreground) => new(Style + "text-properties",
        new XAttribute(Fo + "font-family", family ?? "Arial"), new XAttribute(Fo + "font-size", N(Positive(size ?? 10, 10)) + "pt"),
        new XAttribute(Fo + "font-weight", bold ? "bold" : "normal"), new XAttribute(Fo + "font-style", italic ? "italic" : "normal"),
        new XAttribute(Fo + "color", Color(foreground, "#000000")));

    /// <summary>按原生XML语义去重样式；名称只属于本次工作簿，不使用全局缓存。</summary>
    /// <param name="definition">尚无style:name的完整样式。</param>
    /// <param name="prefix">当前样式角色前缀。</param>
    /// <returns>稳定样式名称。</returns>
    private string Register(XElement definition, string prefix)
    {
        string key = definition.ToString(SaveOptions.DisableFormatting);
        if (_indices.TryGetValue(key, out string? existing)) return existing;
        string name = prefix + (_elements.Count + 1);
        definition.Add(new XAttribute(Style + "name", name)); _elements.Add(definition); _indices.Add(key, name); return name;
    }

    /// <summary>将布局颜色转为ODF六位RGB；透明或非法旧值沿用调用方指定回退。</summary>
    /// <param name="value">布局颜色文本。</param>
    /// <param name="fallback">该属性的明确默认值。</param>
    /// <returns>ODF颜色值。</returns>
    private static string Color(string? value, string fallback) =>
        value is not null && SKColor.TryParse(value, out SKColor color) && color.Alpha > 0 ? $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}" : fallback;

    /// <summary>规范旧布局中未声明或非法的物理尺寸。</summary>
    /// <param name="value">待使用数值。</param>
    /// <param name="fallback">正有限回退值。</param>
    /// <returns>正有限值。</returns>
    private static double Positive(double value, double fallback) => double.IsFinite(value) && value > 0 ? value : fallback;
}

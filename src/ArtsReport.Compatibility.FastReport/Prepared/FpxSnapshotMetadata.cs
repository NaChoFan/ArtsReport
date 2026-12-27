using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport.Prepared;
using ArtsReport.Layout;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>本产品准备布局元数据协议；不是模板JSON、原生数据连接或脚本入口，未知元数据仍由严格属性表拒绝。</summary>
internal static class FpxSnapshotMetadata
{
    private const string ShapeStrokeColor = "ArtsReport.ShapeStrokeColor";
    private const string ShapeFillColor = "ArtsReport.ShapeFillColor";
    private const string LineColor = "ArtsReport.LineColor";
    private const string ForegroundColor = "ArtsReport.Foreground";
    /// <summary>形状专用ARGB属性，仅供形状节点的严格属性表使用，不能扩张所有组件的白名单。</summary>
    internal static readonly string[] ShapeColorAttributes = [ShapeStrokeColor, ShapeFillColor];
    /// <summary>线条专用ARGB属性，仅供线条节点使用。</summary>
    internal static readonly string[] LineColorAttributes = [LineColor];
    internal static readonly string[] ComponentAttributes = ["ArtsReport.FontFamilyNull", "ArtsReport.FontSizeNull", "ArtsReport.ForegroundNull", ForegroundColor, "ArtsReport.FormatString",
        "ArtsReport.BackgroundNull", "ArtsReport.Background", "ArtsReport.BorderLines", "ArtsReport.BorderColor", "ArtsReport.BorderWidth", ..FpxInteractionMetadata.Attributes];
    internal static readonly string[] TextAttributes = [..ComponentAttributes, "ArtsReport.PaddingNull",
        "ArtsReport.LineHeightRatio", "ArtsReport.FixedLineHeight", "ArtsReport.PreserveText", "ArtsReport.UseFontMetricsLineHeight",
        "ArtsReport.NumericValue", "ArtsReport.DateTimeTicks", "ArtsReport.DateTimeKind", "ArtsReport.TimeSpanTicks"];

    internal static void Write(XElement element, LayoutComponent component, TextLayoutContent text)
    {
        WriteComponent(element, component);
        element.SetAttributeValue("ArtsReport.PaddingNull", text.Padding is null);
        element.SetAttributeValue("ArtsReport.PreserveText", text.PreserveText);
        element.SetAttributeValue("ArtsReport.UseFontMetricsLineHeight", text.UseFontMetricsLineHeight);
        element.Add(FpxPreparedLayoutWriter.A("ArtsReport.LineHeightRatio", text.LineHeight), FpxPreparedLayoutWriter.A("ArtsReport.FixedLineHeight", text.FixedLineHeight));
        if (text.NumericValue is double value) element.Add(FpxPreparedLayoutWriter.A("ArtsReport.NumericValue", value));
        if (text.DateTimeValue is DateTime date)
        { element.SetAttributeValue("ArtsReport.DateTimeTicks", date.Ticks.ToString(CultureInfo.InvariantCulture)); element.SetAttributeValue("ArtsReport.DateTimeKind", date.Kind.ToString()); }
        if (text.TimeSpanValue is TimeSpan duration) element.SetAttributeValue("ArtsReport.TimeSpanTicks", duration.Ticks.ToString(CultureInfo.InvariantCulture));
    }

    internal static void WriteComponent(XElement element, LayoutComponent component)
    {
        FpxInteractionMetadata.Write(element, component);
        // v5前景与背景/专用笔画分开保存；原生字段仍只写RGB，不猜测商业FPX的alpha编码。
        WritePrimitiveColor(element, "TextFill", ForegroundColor, component.Foreground);
        // 普通外观与专用内容颜色角色分开投影；版本4只为明确的专用ARGB增加独立元数据。
        if (component.Content is ShapeLayoutContent shape)
        {
            WritePrimitiveColor(element, "Border.Color", ShapeStrokeColor, shape.StrokeColor);
            WritePrimitiveColor(element, "Fill", ShapeFillColor, shape.FillColor);
        }
        else if (component.Content is LineLayoutContent line)
            WritePrimitiveColor(element, "Border.Color", LineColor, line.Color);
        // Shape/Line的原生笔画不能被普通组件边框覆盖；组件自身仍由原有元数据保存。
        if (component.Content is not (ShapeLayoutContent or LineLayoutContent))
        {
            if (Argb(component.Background) is { } background) element.SetAttributeValue("Fill", "#" + background[3..]);
            if (Argb(component.BorderColor) is { } border) element.SetAttributeValue("Border.Color", "#" + border[3..]);
        }
        element.SetAttributeValue("ArtsReport.FontFamilyNull", component.FontFamily is null);
        element.SetAttributeValue("ArtsReport.FontSizeNull", component.FontSize is null);
        element.SetAttributeValue("ArtsReport.ForegroundNull", component.Foreground is null);
        if (component.FormatString is not null) element.SetAttributeValue("ArtsReport.FormatString", component.FormatString);
        element.SetAttributeValue("ArtsReport.BackgroundNull", component.Background is null);
        if (component.Background is not null) element.SetAttributeValue("ArtsReport.Background", component.Background);
        element.SetAttributeValue("ArtsReport.BorderLines", component.BorderLines.ToString());
        element.SetAttributeValue("ArtsReport.BorderColor", component.BorderColor);
        element.Add(FpxPreparedLayoutWriter.A("ArtsReport.BorderWidth", component.BorderWidth));
    }

    internal static void Restore(FpxPreparedXmlNode node, LayoutComponent component)
    {
        var text = (TextLayoutContent)component.Content!;
        RestoreComponent(node, component);
        if (FpxValues.Boolean(node, "ArtsReport.PaddingNull", false)) text.Padding = null;
        text.PreserveText = FpxValues.Boolean(node, "ArtsReport.PreserveText", true);
        text.UseFontMetricsLineHeight = FpxValues.Boolean(node, "ArtsReport.UseFontMetricsLineHeight", false);
        text.NumericValue = Double(node, "ArtsReport.NumericValue");
        if (FpxValues.Text(node, "ArtsReport.DateTimeTicks") is not null)
        {
            long ticks = Ticks(node, "ArtsReport.DateTimeTicks");
            if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks || !Enum.TryParse(FpxValues.Text(node, "ArtsReport.DateTimeKind"), false, out DateTimeKind kind) || !Enum.IsDefined(kind))
                throw FpxDiagnostics.At("FPX日期元数据无效", node);
            text.DateTimeValue = new DateTime(ticks, kind);
        }
        else if (FpxValues.Text(node, "ArtsReport.DateTimeKind") is not null) throw FpxDiagnostics.At("FPX日期元数据不完整", node);
        if (FpxValues.Text(node, "ArtsReport.TimeSpanTicks") is not null) text.TimeSpanValue = TimeSpan.FromTicks(Ticks(node, "ArtsReport.TimeSpanTicks"));
    }

    internal static void RestoreComponent(FpxPreparedXmlNode node, LayoutComponent component)
    {
        FpxInteractionMetadata.Restore(node, component);
        // 格级null标记可表示继承父表；先验证有效投影，再由原有null标记恢复继承意图。
        component.Foreground = RestorePrimitiveColor(node, ForegroundColor, "TextFill", component.Foreground);
        if (FpxValues.Boolean(node, "ArtsReport.FontFamilyNull", false)) component.FontFamily = null;
        if (FpxValues.Boolean(node, "ArtsReport.FontSizeNull", false)) component.FontSize = null;
        if (FpxValues.Boolean(node, "ArtsReport.ForegroundNull", false)) component.Foreground = null;
        component.FormatString = FpxValues.Text(node, "ArtsReport.FormatString");
        if (FpxValues.Boolean(node, "ArtsReport.BackgroundNull", false)) component.Background = null;
        else if (FpxValues.Text(node, "ArtsReport.Background") is not null) component.Background = RestoreColor(node, "ArtsReport.Background", null);
        if (FpxValues.Text(node, "ArtsReport.BorderColor") is not null) component.BorderColor = RestoreColor(node, "ArtsReport.BorderColor", "#000000")!;
        component.BorderWidth = FpxValues.Number(node, "ArtsReport.BorderWidth", component.BorderWidth, true);
        if (FpxValues.Text(node, "ArtsReport.BorderLines") is string borders)
        {
            if (!Enum.TryParse(borders, true, out ArtsReport.Core.ReportBorderLines lines) || (lines & ~ArtsReport.Core.ReportBorderLines.All) != 0)
                throw FpxDiagnostics.At("FPX边框元数据无效", node);
            component.BorderLines = lines;
        }
        if (component.Content is ShapeLayoutContent shape)
        {
            shape.StrokeColor = RestorePrimitiveColor(node, ShapeStrokeColor, "Border.Color", shape.StrokeColor)!;
            shape.FillColor = RestorePrimitiveColor(node, ShapeFillColor, "Fill", shape.FillColor);
        }
        else if (component.Content is LineLayoutContent line)
            line.Color = RestorePrimitiveColor(node, LineColor, "Border.Color", line.Color)!;
    }

    /// <summary>在产品准备页中显式记录容器层级和子对象的相对坐标。</summary>
    internal const string ContainerVersion = "9";

    /// <summary>单元格浮动对象使用版本10，容器使用版本9，明细目标和参数使用版本8，普通交互及输出限制使用版本7，否则沿用原有颜色版本。</summary>
    /// <param name="elements">生成的页树，读取时也可传入完整根节点。</param>
    /// <returns>当前所需的自有快照版本。</returns>
    internal static string SnapshotVersion(XElement elements) =>
        FpxInteractionMetadata.RequiresTableCellVersion(elements) ? FpxInteractionMetadata.TableCellVersion :
        elements.Descendants("ContainerObject").Any() ? ContainerVersion :
        FpxInteractionMetadata.RequiresDetailVersion(elements) ? FpxInteractionMetadata.DetailVersion :
        FpxInteractionMetadata.IsRequired(elements) ? FpxInteractionMetadata.Version :
        HasForegroundColors(elements) ? "5" : HasPrimitiveColors(elements) ? "4" : elements.DescendantsAndSelf().Attributes().Any(attribute =>
        (attribute.Name == "ArtsReport.Background" || attribute.Name == "ArtsReport.BorderColor") && Argb(attribute.Value) is not null) ? "3" : "2";

    /// <summary>新版包含前序版本的能力。先检查新增字段，避免旧版本提前返回而漏过最低版本校验。</summary>
    /// <param name="root">已完成XML预算校验的准备文件根。</param>
    /// <exception cref="InvalidDataException">版本未知，或旧版夹带不属于该版本的元数据。</exception>
    internal static void ValidateVersion(XElement root)
    {
        string? version = root.Attribute("ArtsReport.SnapshotVersion")?.Value;
        if (version == FpxInteractionMetadata.TableCellVersion) return;
        if (FpxInteractionMetadata.RequiresTableCellVersion(root))
            throw FpxDiagnostics.At("FPX单元格浮动对象需要快照版本10", root);
        if (version == ContainerVersion) return;
        if (root.Descendants().Attributes("ArtsReport.Container").Any())
            throw FpxDiagnostics.At("FPX产品容器需要快照版本9", root);
        if (version == FpxInteractionMetadata.DetailVersion) return;
        if (FpxInteractionMetadata.RequiresDetailVersion(root))
            throw FpxDiagnostics.At("FPX产品明细目标和参数需要快照版本8", root);
        if (version == FpxInteractionMetadata.Version) return;
        if (version is not (null or "1" or "2" or "3" or "4" or "5"))
            throw FpxDiagnostics.At("FPX产品快照版本尚未支持", root);
        if (FpxInteractionMetadata.IsRequired(root))
            throw FpxDiagnostics.At("FPX产品输出标志、链接及大纲元数据需要快照版本7", root);
        if (HasForegroundColors(root) && version != "5")
            throw FpxDiagnostics.At("FPX产品前景ARGB颜色元数据需要快照版本5", root);
        if (HasPrimitiveColors(root) && version is not ("4" or "5"))
            throw FpxDiagnostics.At("FPX产品专用ARGB颜色元数据需要快照版本4", root);
        if (version is not ("3" or "4" or "5") && SnapshotVersion(root) == "3")
            throw FpxDiagnostics.At("FPX产品ARGB颜色元数据需要快照版本3", root);
    }

    /// <summary>投影明确专用ARGB，保留零alpha的原RGB；非ARGB沿旧原生规则处理，不修改源内容。</summary>
    /// <param name="element">本次生成的独立节点。</param><param name="native">原生RGB字段。</param>
    /// <param name="owned">角色明确的自有字段。</param><param name="value">可为空的专用填色或笔画。</param>
    private static void WritePrimitiveColor(XElement element, string native, string owned, string? value)
    {
        if (Argb(value) is not string color) return;
        element.SetAttributeValue(native, "#" + color[3..]); element.SetAttributeValue(owned, color);
    }

    /// <summary>在原生RGB已经严格恢复后恢复专用ARGB，校验实际投影一致，防止默认色或错误角色掩盖损坏。</summary>
    /// <param name="node">已通过种类白名单的组件。</param><param name="owned">自有专用字段。</param>
    /// <param name="native">应存在的原生RGB投影字段。</param><param name="fallback">无自有字段时沿原结果，包括null填色。</param>
    /// <returns>明确ARGB或原恢复值。</returns><exception cref="InvalidDataException">自有色非法、缺投影或与原生色不符。</exception>
    private static string? RestorePrimitiveColor(FpxPreparedXmlNode node, string owned, string native, string? fallback)
    {
        if (FpxValues.Text(node, owned) is not string value) return fallback;
        string color = Argb(value) ?? throw FpxDiagnostics.At("FPX产品专用ARGB颜色元数据无效：" + owned, node);
        if (FpxValues.Text(node, native) is null || !string.Equals(FrxReportTemplateSerializer.PreparedColor(node, native, null), "#" + color[3..], StringComparison.OrdinalIgnoreCase))
            throw FpxDiagnostics.At("FPX产品专用ARGB颜色与原生RGB投影不一致：" + owned, node);
        return color;
    }

    /// <summary>新字段出现即要求版本4，即使其值非法也不能在旧版本下被当作未使用字段忽略。</summary>
    /// <param name="elements">已受结构预算约束的页树或文档。</param><returns>是否出现任何专用颜色声明。</returns>
    private static bool HasPrimitiveColors(XElement elements) => elements.DescendantsAndSelf().Attributes().Any(attribute =>
        ShapeColorAttributes.Concat(LineColorAttributes).Any(name => attribute.Name == name));

    /// <summary>前景属性出现即要求版本5，非法值也不能在旧版本中被静默忽略。</summary>
    /// <param name="elements">受结构预算约束的页树或完整文档。</param><returns>是否声明自有前景颜色。</returns>
    private static bool HasForegroundColors(XElement elements) => elements.DescendantsAndSelf().Attributes().Any(attribute => attribute.Name == ForegroundColor);

    /// <summary>恢复自有颜色：ARGB按明确八位十六进制处理，其余写法继续委托旧RGB规则。</summary>
    /// <param name="node">当前组件。</param>
    /// <param name="name">仅供内部调用的自有颜色属性名。</param>
    /// <param name="fallback">沿用原属性默认值。</param>
    /// <returns>规范ARGB或既有RGB/空颜色。</returns>
    private static string? RestoreColor(FpxPreparedXmlNode node, string name, string? fallback) =>
        Argb(FpxValues.Text(node, name)) ?? FrxReportTemplateSerializer.PreparedColor(node, name, fallback);

    /// <summary>只识别明确#AARRGGBB，保留零alpha的RGB；不猜测原生整数颜色或其他编码。</summary>
    /// <param name="value">准备布局或产品元数据中的颜色。</param>
    /// <returns>合法八位颜色的大写形式；其他写法交回既有验证器。</returns>
    private static string? Argb(string? value)
    {
        string? color = value?.Trim();
        return color is { Length: 9 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit) ? color.ToUpperInvariant() : null;
    }

    private static double? Double(FpxPreparedXmlNode node, string name)
    {
        string? text = FpxValues.Text(node, name); if (text is null) return null;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) return value;
        throw FpxDiagnostics.At("FPX原值数值元数据无效：" + name, node);
    }

    private static long Ticks(FpxPreparedXmlNode node, string name) => long.TryParse(FpxValues.Text(node, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)
        ? value : throw FpxDiagnostics.At("FPX原值时钟元数据无效：" + name, node);

    internal static int PageNumber(FpxPreparedXmlNode node, string name, int fallback)
    {
        string? text = FpxValues.Text(node, name); if (text is null) return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0) return value;
        throw FpxDiagnostics.At("FPX页码元数据无效：" + name, node);
    }
}

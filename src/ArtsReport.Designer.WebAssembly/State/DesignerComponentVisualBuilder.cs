using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 为设计画布生成安全、确定的组件视觉描述，使画布预览与最终报表样式保持一致。
/// </summary>
public static partial class DesignerComponentVisualBuilder
{
    /// <summary>构建样式库预览卡的安全 CSS，使编辑器中的样式样张与画布解析规则一致。</summary>
    /// <param name="style">需要预览的全局样式。</param>
    /// <returns>可直接用于样式卡预览区域的安全 CSS。</returns>
    public static string BuildReportStylePreview(ReportStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        string font = SanitizeFontFamily(style.ApplyFont ? style.FontFamily : "Arial");
        double fontSize = Math.Clamp(style.ApplyFont ? style.FontSize : 10, 1, 200);
        string foreground = NormalizeColor(style.ApplyTextFill ? style.Foreground : null, "#1f2328");
        string background = NormalizeColor(style.ApplyFill ? style.Background : null, "transparent");
        ReportBorderLines borderLines = style.ApplyBorder ? style.BorderLines : ReportBorderLines.None;
        string borderColor = NormalizeColor(style.BorderColor, "#000000");
        double borderWidth = Math.Clamp(style.BorderWidth, 0, 20);
        string decoration = style.ApplyFont && style.Underline ? UnderlineCss : string.Empty;
        return FormattableString.Invariant($"font-family:'{font}';font-size:{fontSize:0.###}pt;color:{foreground};background:{background};font-weight:{(style.ApplyFont && style.Bold ? 700 : 400)};font-style:{(style.ApplyFont && style.Italic ? "italic" : "normal")};{decoration}{BuildBorders(borderLines, borderWidth, borderColor)}");
    }

    /// <summary>构建组件视觉容器的 CSS，包含命名样式、内联样式和独立边框。</summary>
    /// <param name="component">待显示的报表组件。</param>
    /// <param name="styles">报表命名样式集合。</param>
    /// <returns>可直接用于 Blazor style 属性的安全 CSS。</returns>
    public static string BuildBaseStyle(ReportComponent component, IEnumerable<ReportStyle> styles)
        => BuildBaseStyle(component, styles, 1);

    /// <summary>构建画布缩放后的内容样式；字号与边框按视口比例显示，不写回模板或改变样式卡的默认比例。</summary>
    /// <param name="component">待显示组件。</param>
    /// <param name="styles">命名样式集合。</param>
    /// <param name="zoomScale">正有限的显示比例，1为100%。</param>
    /// <returns>仅用于画布内容层的安全CSS。</returns>
    public static string BuildBaseStyle(ReportComponent component, IEnumerable<ReportStyle> styles, double zoomScale)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(styles);
        ValidateZoomScale(zoomScale);
        ReportStyle? named = DesignerState.FindComponentStyle(component, styles);
        string foreground = NormalizeColor(component.Foreground ?? (named?.ApplyTextFill == true ? named.Foreground : null), "#1f2328");
        string background = NormalizeColor(component.Background ?? (named?.ApplyFill == true ? named.Background : null), "transparent");
        bool useInlineBorder = named?.ApplyBorder != true || component.BorderLines != ReportBorderLines.None;
        ReportBorderLines borderLines = useInlineBorder ? component.BorderLines : named!.BorderLines;
        // 表格外边由边缘单元格决定，直线使用专用笔画。重复叠画组件框会覆盖单边颜色和显式无边框。
        if (component is TableObject or LineObject) borderLines = ReportBorderLines.None;
        double borderWidth = Math.Min(ReportBorderWidthConverter.NormalizePixels(useInlineBorder ? component.BorderWidth : named!.BorderWidth), 20);
        string borderColor = NormalizeColor(useInlineBorder ? component.BorderColor : named!.BorderColor, "#000000");
        return $"{BuildFontStyle(component, named, zoomScale)}color:{foreground};background:{background};{BuildBorders(borderLines, borderWidth * zoomScale, borderColor)}";
    }

    /// <summary>为原位编辑器复用画布字体与装饰，编辑框保留自己的边框和背景。</summary>
    /// <param name="text">当前双击编辑的普通文本。</param>
    /// <param name="styles">可供继承的命名样式。</param>
    /// <param name="zoomScale">画布缩放倍率，1 表示原始大小。</param>
    /// <returns>不影响其他输入控件的局部字体声明。</returns>
    internal static string BuildInlineTextFont(TextObject text, IEnumerable<ReportStyle> styles, double zoomScale)
    {
        ValidateZoomScale(zoomScale);
        var named = DesignerState.FindComponentStyle(text, styles);
        return BuildFontStyle(text, named, zoomScale) + (text.ResolveUnderline(named) ? UnderlineCss : string.Empty);
    }

    /// <summary>按内联字体、启用的命名字体和默认字体依次解析画布字形。</summary>
    /// <param name="component">提供可空字体覆盖的组件。</param>
    /// <param name="named">可选的命名样式，禁用字体时不参与解析。</param>
    /// <param name="zoomScale">已校验的画布缩放倍率。</param>
    /// <returns>经清理的字体族、缩放后字号、字重与斜体声明。</returns>
    private static string BuildFontStyle(ReportComponent component, ReportStyle? named, double zoomScale)
    {
        var inherited = named?.ApplyFont == true ? named : null;
        string font = SanitizeFontFamily(component.FontFamily ?? inherited?.FontFamily ?? "Arial");
        double size = Math.Clamp(component.FontSize ?? inherited?.FontSize ?? 10, 1, 200);
        bool bold = component.Bold ?? inherited?.Bold ?? false;
        bool italic = component.Italic ?? inherited?.Italic ?? false;
        return FormattableString.Invariant($"font-family:'{font}';font-size:{size * zoomScale:0.###}pt;font-weight:{(bold ? 700 : 400)};font-style:{(italic ? "italic" : "normal")};");
    }

    private const string UnderlineCss = "text-decoration:underline;text-decoration-skip-ink:none;";

    /// <summary>构建文本组件的换行、水平/垂直对齐和旋转样式。</summary>
    /// <param name="text">文本组件。</param>
    /// <returns>文本内容层 CSS。</returns>
    public static string BuildTextStyle(TextObject text) => BuildTextStyle(text, new DesignerViewportState());

    /// <summary>将毫米留白和固定行高按组件外框使用的相同比例换算到画布，文本在扣除留白后对齐并裁切。</summary>
    /// <param name="text">保留原始文字和毫米尺寸的普通文本组件。</param>
    /// <param name="viewport">画布当前的缩放与毫米换算规则。</param>
    /// <param name="styles">可选命名样式表，未提供时只显示内联下划线。</param>
    /// <returns>仅影响内容层的样式，不改变组件位置和尺寸。</returns>
    internal static string BuildTextStyle(TextObject text, DesignerViewportState viewport, IEnumerable<ReportStyle>? styles = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(viewport);
        string horizontal = text.HorizontalAlignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "right", _ => "left" };
        string justify = text.HorizontalAlignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "flex-end", _ => "flex-start" };
        string vertical = text.VerticalAlignment switch { TextVerticalAlignment.Center => "center", TextVerticalAlignment.Bottom => "flex-end", _ => "flex-start" };
        double lineHeight = text.LineHeight > 0 ? Math.Clamp(text.LineHeight, .5, 5) : 1.2;
        string lineHeightCss = text.FixedLineHeight > 0 ? FormattableString.Invariant($"{viewport.ToPixels(text.FixedLineHeight):0.###}px") : lineHeight.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        // 用内容层自身的边界裁剪，避免仅设置 padding 时长行仍能画到内留白上。
        string inset = ReportPaddingGeometry.Copy(text.Padding) is { } padding
            ? FormattableString.Invariant($"position:absolute;inset:{viewport.ToPixels(padding.Top):0.###}px {viewport.ToPixels(padding.Right):0.###}px {viewport.ToPixels(padding.Bottom):0.###}px {viewport.ToPixels(padding.Left):0.###}px;width:auto;height:auto;")
            : string.Empty;
        double angle = Math.Clamp(text.Angle, -3600, 3600);
        string decoration = text.ResolveUnderline(styles is null ? null : DesignerState.FindComponentStyle(text, styles)) ? UnderlineCss : string.Empty;
        return FormattableString.Invariant($"{inset}padding:0;text-align:{horizontal};justify-content:{justify};align-items:{vertical};white-space:{(text.WordWrap ? "pre-wrap" : "pre")};overflow-wrap:anywhere;line-height:{lineHeightCss};{decoration}transform:rotate({angle:0.###}deg);");
    }

    /// <summary>构建设计期逐字符格阵 CSS，固定尺寸与自动字体尺寸使用同一毫米口径。</summary>
    public static string BuildCellularGridStyle(CellularTextObject text)
    {
        ArgumentNullException.ThrowIfNull(text);
        double fontMillimeters = Math.Max(1, text.FontSize ?? 10) * .3527777778;
        double cellWidth = text.CellWidth > 0 ? text.CellWidth : Math.Max(1, fontMillimeters * .8);
        double spacing = Math.Max(0, text.HorizontalSpacing);
        int columns = Math.Max(1, (int)Math.Floor((text.Width + spacing) / (cellWidth + spacing)));
        return FormattableString.Invariant($"display:grid;grid-template-columns:repeat({columns},1fr);gap:{spacing * 3.78:0.###}px;width:100%;height:100%;align-content:start;");
    }

    /// <summary>生成设计期格阵字符及空格占位，使组件外观可直接辨认而非退化为普通文本。</summary>
    public static IReadOnlyList<string> GetCellularPreviewCells(CellularTextObject text)
    {
        ArgumentNullException.ThrowIfNull(text);
        double fontMillimeters = Math.Max(1, text.FontSize ?? 10) * .3527777778;
        double cellWidth = text.CellWidth > 0 ? text.CellWidth : Math.Max(1, fontMillimeters * .8);
        double cellHeight = text.CellHeight > 0 ? text.CellHeight : Math.Max(1, fontMillimeters * 1.2);
        int columns = Math.Max(1, (int)Math.Floor((text.Width + Math.Max(0, text.HorizontalSpacing)) / (cellWidth + Math.Max(0, text.HorizontalSpacing))));
        int rows = Math.Max(1, (int)Math.Floor((text.Height + Math.Max(0, text.VerticalSpacing)) / (cellHeight + Math.Max(0, text.VerticalSpacing))));
        string[] characters = GetDisplayText(text).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).EnumerateRunes().Select(rune => rune.ToString()).ToArray();
        return Enumerable.Range(0, columns * rows).Select(index => index < characters.Length ? characters[index] : string.Empty).ToArray();
    }

    /// <summary>构建设计期邮编分段 CSS，使段数量和 FastReport 的相邻段原点距离直接可见。</summary>
    /// <param name="zipCode">邮编组件。</param>
    /// <returns>可直接应用到邮编预览容器的 CSS。</returns>
    public static string BuildZipCodeGridStyle(ZipCodeObject zipCode)
    {
        ArgumentNullException.ThrowIfNull(zipCode);
        int count = Math.Clamp(zipCode.SegmentCount, 1, 64);
        double segmentWidth = Math.Max(.1, zipCode.SegmentWidth);
        double gap = Math.Max(0, zipCode.Spacing - segmentWidth);
        return FormattableString.Invariant($"grid-template-columns:repeat({count},minmax(0,{segmentWidth:0.###}fr));column-gap:{gap * 3.78:0.###}px;");
    }

    /// <summary>生成只包含数字的邮编预览段，并补齐空段以保持设计期结构稳定。</summary>
    /// <param name="zipCode">邮编组件。</param>
    /// <returns>长度等于有效段数量的数字或空字符串集合。</returns>
    public static IReadOnlyList<string> GetZipCodePreviewSegments(ZipCodeObject zipCode)
    {
        ArgumentNullException.ThrowIfNull(zipCode);
        int count = Math.Clamp(zipCode.SegmentCount, 1, 64);
        string digits = new(GetDisplayText(zipCode).Where(char.IsDigit).Take(count).ToArray());
        if (digits.Length == 0) digits = new((zipCode.Text ?? string.Empty).Where(char.IsDigit).Take(count).ToArray());
        return Enumerable.Range(0, count).Select(index => index < digits.Length ? digits[index].ToString() : string.Empty).ToArray();
    }

    /// <summary>获取组件在设计期应显示的主要文本；表达式优先于静态值。</summary>
    /// <param name="component">目标组件。</param>
    /// <returns>不会包含活动 HTML 标记的显示文本。</returns>
    public static string GetDisplayText(ReportComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return component switch
        {
            TextObject text => string.IsNullOrWhiteSpace(text.Expression) ? text.Text : text.Expression,
            BarcodeObject barcode => string.IsNullOrWhiteSpace(barcode.Expression) ? barcode.Value : barcode.Expression,
            RFIDLabel => "RFID 标签",
            CheckBoxObject checkBox => string.IsNullOrWhiteSpace(checkBox.Expression) ? checkBox.Text : $"{checkBox.Text} · {checkBox.Expression}",
            RichTextObject richText => string.IsNullOrWhiteSpace(richText.Expression)
                ? RichTextPlainTextConverter.ToPlainText(new RichTextLayoutContent
                {
                    Content = richText.Content,
                    IsHtml = richText.IsHtml,
                    IsRtf = richText.IsRtf,
                    ConvertRichText = richText.ConvertRichText,
                    PicturesInParagraph = richText.PicturesInParagraph,
                })
                : richText.Expression,
            ChartObject chart => chart.Title,
            MatrixObject matrix => string.IsNullOrWhiteSpace(matrix.CornerText) ? "交叉表" : matrix.CornerText,
            SubreportObject subreport => subreport.TemplateReference,
            PictureObject picture => picture.Source,
            _ => component.Name,
        } ?? string.Empty;
    }

    /// <summary>获取复选框当前设计期状态对应的商业版兼容符号。</summary>
    /// <param name="checkBox">待预览的复选框。</param>
    /// <returns>带方框语义的 Unicode 符号。</returns>
    public static string GetCheckBoxSymbol(CheckBoxObject checkBox)
    {
        ArgumentNullException.ThrowIfNull(checkBox);
        return CheckBoxSymbolFormatter.GetSymbol(new CheckBoxLayoutContent
        {
            IsChecked = checkBox.IsChecked,
            CheckedSymbol = checkBox.CheckedSymbol,
            UncheckedSymbol = checkBox.UncheckedSymbol,
        });
    }

    /// <summary>判断图片来源能否由浏览器安全直接显示，拒绝脚本协议和本机路径。</summary>
    /// <param name="source">模板中的图片来源。</param>
    /// <returns>支持的 data:image、http、https 或 blob 地址；否则返回空。</returns>
    public static string? GetSafePictureSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        string trimmed = source.Trim();
        if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return trimmed;
        return null;
    }

    /// <summary>获取表格单元格的设计期文本。</summary>
    /// <param name="cell">表格单元格。</param>
    /// <returns>表达式或静态文本。</returns>
    public static string GetCellText(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return string.IsNullOrWhiteSpace(cell.Expression) ? cell.Text : cell.Expression;
    }

    /// <summary>构建表格单元格的安全覆盖样式，使矩形批量格式在画布立即可见。</summary>
    /// <param name="cell">目标单元格。</param>
    /// <returns>只包含单元格显式覆盖项的 CSS。</returns>
    public static string BuildTableCellStyle(TableCell cell)
        => BuildTableCellStyle(cell, 1);

    /// <summary>按画布比例显示单元格显式字体、边框及物理留白；未指定字体继续继承已缩放组件字体，不重复缩放。</summary>
    /// <param name="cell">目标单元格。</param>
    /// <param name="zoomScale">正有限的显示比例。</param>
    /// <returns>缩放后的单元格覆盖CSS。</returns>
    public static string BuildTableCellStyle(TableCell cell, double zoomScale)
        => BuildTableCellStyle(cell, zoomScale, false);

    /// <summary>已有独立矢量边框层时，表格单元格只负责文字、底色和交互，不重复画浏览器默认边框。</summary>
    /// <param name="cell">当前格。</param>
    /// <param name="zoomScale">画布缩放比例。</param>
    /// <param name="vectorBorders">是否已经由表格矢量层接管全部边框。</param>
    /// <returns>可用于单元格的内联样式。</returns>
    internal static string BuildTableCellStyle(TableCell cell, double zoomScale, bool vectorBorders)
    {
        ArgumentNullException.ThrowIfNull(cell);
        ValidateZoomScale(zoomScale);
        List<string> declarations = [];
        declarations.Add(cell.WordWrap ? "white-space:pre-wrap" : "white-space:pre");
        if (cell.Padding is { } padding)
        {
            var copy = ReportPaddingGeometry.Copy(padding)!;
            declarations.Add(FormattableString.Invariant($"padding:{copy.Top * zoomScale}mm {copy.Right * zoomScale}mm {copy.Bottom * zoomScale}mm {copy.Left * zoomScale}mm"));
        }
        if (!string.IsNullOrWhiteSpace(cell.FontFamily)) declarations.Add($"font-family:'{SanitizeFontFamily(cell.FontFamily)}'");
        if (cell.FontSize is > 0) declarations.Add(FormattableString.Invariant($"font-size:{Math.Clamp(cell.FontSize.Value, 1, 200) * zoomScale:0.###}pt"));
        if (!string.IsNullOrWhiteSpace(cell.Foreground)) declarations.Add($"color:{NormalizeColor(cell.Foreground, "inherit")}");
        if (!string.IsNullOrWhiteSpace(cell.Background)) declarations.Add($"background-color:{NormalizeColor(cell.Background, "transparent")}");
        if (cell.Bold is not null) declarations.Add($"font-weight:{(cell.Bold.Value ? 700 : 400)}");
        if (cell.Italic is not null) declarations.Add($"font-style:{(cell.Italic.Value ? "italic" : "normal")}");
        declarations.Add($"text-align:{cell.HorizontalAlignment.ToString().ToLowerInvariant()}");
        declarations.Add($"vertical-align:{cell.VerticalAlignment.ToString().ToLowerInvariant()}");
        if (vectorBorders) return string.Join(';', declarations) + ";border:none;";
        if (GetTableCellBorderWarning(cell) is not null)
        {
            // 保存未实现样式不等于能绘制它；设计期显示诊断轮廓而不是伪造实线效果。
            declarations.Add("border:none;outline:2px dotted #b45309;outline-offset:-2px");
            return string.Join(';', declarations) + ";";
        }
        if (cell.BorderLines is ReportBorderLines lines)
        {
            declarations.Add(BuildBorders(lines, Math.Clamp(cell.BorderWidth ?? 1, 0, 20) * zoomScale, NormalizeColor(cell.BorderColor, "#000000")));
        }
          if (cell.BorderSides is not null)
          {
              TableLayoutCell layout = BorderLayout(cell);
              foreach (var (line, name) in new[] { (ReportBorderLines.Left, "left"), (ReportBorderLines.Top, "top"), (ReportBorderLines.Right, "right"), (ReportBorderLines.Bottom, "bottom") })
              {
                  var border = TableCellBorderResolver.Resolve(new LayoutComponent(), layout, line);
                  declarations.Add(border.Visible ? FormattableString.Invariant($"border-{name}:{border.Width * zoomScale:0.###}px solid {NormalizeColor(border.Color, "#000000")}") : $"border-{name}:none");
              }
          }
        return string.Join(';', declarations) + ";";
    }

    /// <summary>返回设计期未实现边线的说明；空表示可沿用实线绘制，不代表其他模板能力均可运行。</summary>
    /// <param name="cell">单元格模型。</param>
    /// <returns>诊断文字或null，不输出单据正文。</returns>
    public static string? GetTableCellBorderWarning(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        if (cell.BorderStyle is null or ReportBorderStyle.Solid
            && cell.BorderSides?.Left?.Style is null or ReportBorderStyle.Solid
            && cell.BorderSides?.Top?.Style is null or ReportBorderStyle.Solid
            && cell.BorderSides?.Right?.Style is null or ReportBorderStyle.Solid
            && cell.BorderSides?.Bottom?.Style is null or ReportBorderStyle.Solid) return null;
        TableLayoutCell layout = BorderLayout(cell);
        foreach (ReportBorderLines line in new[] { ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom })
        {
            var border = TableCellBorderResolver.ResolveForDiagnostics(new LayoutComponent(), layout, line);
            if (border.Style != ReportBorderStyle.Solid)
                return $"单格 CSS 无法独立表示边框样式{border.Style}，请在完整表格中查看。橙色轮廓仅用于诊断，不是打印效果。";
        }
        return null;
    }

    private static TableLayoutCell BorderLayout(TableCell cell) => new()
    {
        ColumnSpan = cell.ColumnSpan, RowSpan = cell.RowSpan,
        BorderLines = cell.BorderLines, BorderColor = cell.BorderColor, BorderWidth = cell.BorderWidth,
        BorderStyle = cell.BorderStyle, BorderSides = cell.BorderSides,
    };

    /// <summary>在格式化CSS前拒绝非法比例，避免NaN/无穷进入浏览器布局；不通过钳制掩盖调用方错误。</summary>
    private static void ValidateZoomScale(double zoomScale)
    {
        if (!double.IsFinite(zoomScale) || zoomScale <= 0 || zoomScale > 4)
            throw new ArgumentOutOfRangeException(nameof(zoomScale), "画布显示比例必须为不超过4的正有限值。");
    }

    /// <summary>把外部颜色值规范成安全 CSS 颜色，不合法时使用回退值。</summary>
    /// <param name="value">待验证颜色。</param>
    /// <param name="fallback">不合法时的颜色。</param>
    /// <returns>安全颜色。</returns>
    public static string NormalizeColor(string? value, string fallback)
    {
        string candidate = value?.Trim() ?? string.Empty;
        return CssColorPattern().IsMatch(candidate) ? candidate : fallback;
    }

    private static string BuildBorders(ReportBorderLines lines, double width, string color)
    {
        string value = FormattableString.Invariant($"{width:0.###}px solid {color}");
        return $"border-left:{(lines.HasFlag(ReportBorderLines.Left) ? value : "none")};border-top:{(lines.HasFlag(ReportBorderLines.Top) ? value : "none")};border-right:{(lines.HasFlag(ReportBorderLines.Right) ? value : "none")};border-bottom:{(lines.HasFlag(ReportBorderLines.Bottom) ? value : "none")};";
    }

    private static string StripMarkup(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return WebUtility.HtmlDecode(HtmlTagPattern().Replace(value, string.Empty));
    }

    private static string SanitizeFontFamily(string value)
    {
        string sanitized = value.Replace("'", string.Empty, StringComparison.Ordinal).Replace("\"", string.Empty, StringComparison.Ordinal).Replace(";", string.Empty, StringComparison.Ordinal).Replace(":", string.Empty, StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(sanitized) ? "Arial" : sanitized.Trim();
    }

    [GeneratedRegex("^(#[0-9a-fA-F]{3,8}|[a-zA-Z]{3,24}|rgba?\\([0-9.,% ]+\\)|hsla?\\([0-9.,% ]+\\))$", RegexOptions.CultureInvariant)]
    private static partial Regex CssColorPattern();

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagPattern();
}

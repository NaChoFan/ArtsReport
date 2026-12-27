using System.Globalization;
using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering.Navigation;

namespace ArtsReport.Rendering;

/// <summary>
/// 提供 HTML 报表渲染能力。
/// </summary>
public sealed class HtmlReportRenderer : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Html;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string html = BuildHtml(context, cancellationToken);
        byte[] content = Encoding.UTF8.GetBytes(html);

        return Task.FromResult(new RenderResult(RenderFormat.Html, "text/html; charset=utf-8", content));
    }

    private static string BuildHtml(RenderContext context, CancellationToken cancellationToken)
    {
        StringBuilder builder = new();
        builder.AppendLine("<!doctype html>");
        builder.AppendLine("<html lang=\"zh-CN\">");
        builder.AppendLine("<head>");
        builder.AppendLine("<meta charset=\"utf-8\">");
        builder.AppendLine($"<title>{Encode(context.Title)}</title>");
        builder.AppendLine("<style>");
        builder.AppendLine("body{margin:0;background:#f4f5f7;font-family:Arial,'Microsoft YaHei',sans-serif;color:#1f2328;}");
        builder.AppendLine(".report-page{position:relative;margin:24px auto;background:#fff;box-shadow:0 2px 12px rgba(0,0,0,.12);overflow:hidden;}");
        builder.AppendLine(".report-band{position:absolute;left:0;right:0;border-bottom:1px dashed #d0d7de;}");
        builder.AppendLine(".report-component{position:absolute;box-sizing:border-box;overflow:hidden;}");
        builder.AppendLine(".text-object{white-space:pre-wrap;font-size:13px;line-height:1.35;}");
        builder.AppendLine(".picture-object{border:1px solid #d0d7de;background:#f6f8fa;color:#57606a;display:flex;align-items:center;justify-content:center;font-size:12px;}");
        builder.AppendLine(".table-object table{width:100%;height:100%;border-collapse:collapse;font-size:12px;}");
        builder.AppendLine(".table-object td{border:1px solid #d0d7de;padding:2px 4px;vertical-align:top;}");
        builder.AppendLine(".barcode-object{border:1px solid #d0d7de;background:#fff;color:#1f2328;font-size:10px;text-align:center;}");
        builder.AppendLine(".barcode-object svg,.chart-object svg{width:100%;height:100%;display:block;}");
        builder.AppendLine(".chart-object{border:1px solid #d0d7de;background:#fff;color:#0969da;font-size:11px;}");
        builder.AppendLine(".subreport-object{border:1px dashed #8c959f;background:#fffdf0;color:#57606a;font-size:12px;text-align:center;}");
        builder.AppendLine(".subreport-message{padding:4px;}");
        builder.AppendLine(".report-watermark{position:absolute;inset:0;display:flex;align-items:center;justify-content:center;pointer-events:none;overflow:hidden;user-select:none;}");
        builder.AppendLine(".report-watermark-text{white-space:nowrap;font-weight:600;transform-origin:center;}");
        builder.AppendLine(".report-hyperlink{color:inherit;text-decoration:none;display:block;width:100%;height:100%;}");
        builder.AppendLine("@media print{.report-component[data-printable=false]{display:none!important;}}");
        builder.AppendLine("@media print{.report-rfid{display:none!important;}}");
        if (context.Format != RenderFormat.Html || context.Purpose == RenderPurpose.Print)
            builder.AppendLine(".report-rfid{display:none!important;}");
        builder.AppendLine("</style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");

        var interaction = context.Purpose == RenderPurpose.Preview ? context.FormatOptions as HtmlPreviewInteraction : null;
        foreach (ReportLayoutPage page in context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages)
        {
            AppendPage(builder, page, interaction);
        }

        builder.AppendLine("</body>");
        builder.AppendLine("</html>");

        return builder.ToString();
    }

    /// <summary>按物理页顺序输出纸张、水印和报表带，传递点击后需要恢复的来源页码。</summary>
    /// <param name="builder">当前 HTML 正文。</param>
    /// <param name="page">已准备的物理页。</param>
    /// <param name="interaction">仅预览允许提供的交互配置。</param>
    private static void AppendPage(StringBuilder builder, ReportLayoutPage page, HtmlPreviewInteraction? interaction)
    {
        builder.Append($"<section id=\"page-{page.PageNumber}\" class=\"report-page\" data-page=\"{page.PageNumber}\" style=\"");
        AppendSize(builder, page.Width, page.Height);
        if (page.ContinuationTop is double top)
            builder.Append("clip-path:inset(").Append(ToPixel(top)).Append("px 0 0 0);");
        builder.AppendLine("\">");

        if (page.Watermark is { } backWatermark)
        {
            AppendWatermark(builder, backWatermark, onTop: false);
        }

        foreach (LayoutBand band in page.Bands)
        {
            AppendBand(builder, band, (page.PageNumber, interaction));
        }

        if (page.Watermark is { } frontWatermark)
        {
            AppendWatermark(builder, frontWatermark, onTop: true);
        }

        builder.AppendLine("</section>");
    }

    private static void AppendWatermark(StringBuilder builder, LayoutWatermark watermark, bool onTop)
    {
        if (!string.IsNullOrWhiteSpace(watermark.ImageBase64) && watermark.ShowImageOnTop == onTop)
        {
            double opacity = Math.Clamp(1.0 - watermark.ImageTransparency, 0, 1);
            string objectFit = watermark.ImageSize switch
            {
                WatermarkImageSize.Stretch => "fill",
                WatermarkImageSize.Zoom => "contain",
                _ => "none",
            };
            string zIndex = onTop ? "z-index:20;" : "z-index:0;";
            builder.Append($"<div class=\"report-watermark report-watermark-image\" style=\"{zIndex}opacity:{opacity.ToString("0.###", CultureInfo.InvariantCulture)};\">");
            builder.Append($"<img alt=\"\" src=\"data:image/png;base64,{Encode(watermark.ImageBase64)}\" style=\"width:100%;height:100%;object-fit:{objectFit};\" />");
            builder.AppendLine("</div>");
        }

        if (!string.IsNullOrWhiteSpace(watermark.Text) && watermark.ShowTextOnTop == onTop)
        {
            string angle = watermark.TextRotation switch
            {
                WatermarkTextRotation.Vertical => "90deg",
                WatermarkTextRotation.ForwardDiagonal => "-45deg",
                WatermarkTextRotation.BackwardDiagonal => "45deg",
                _ => "0deg",
            };
            string zIndex = onTop ? "z-index:21;" : "z-index:0;";
            string color = FormatCssWatermarkColor(watermark.TextColor);
            string fontSize = Math.Max(8, watermark.FontSize).ToString("0.##", CultureInfo.InvariantCulture);
            builder.Append($"<div class=\"report-watermark\" style=\"{zIndex}\">");
            builder.Append($"<span class=\"report-watermark-text\" style=\"font-family:'{Encode(watermark.FontFamily)}';font-size:{fontSize}pt;color:{color};transform:rotate({angle});\">{Encode(watermark.Text)}</span>");
            builder.AppendLine("</div>");
        }
    }

    private static string FormatCssWatermarkColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return "rgba(128,128,128,0.16)";
        string trimmed = color.Trim();
        if (trimmed.Length == 9 && trimmed[0] == '#' &&
            byte.TryParse(trimmed.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) &&
            byte.TryParse(trimmed.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(trimmed.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(trimmed.AsSpan(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return $"rgba({r},{g},{b},{(a / 255.0).ToString("0.###", CultureInfo.InvariantCulture)})";
        }

        return EncodeColor(trimmed);
    }

    /// <summary>按布局坐标输出报表带。仅开启折叠时写入带类型和可确定的组头层级。</summary>
    /// <param name="builder">当前 HTML 正文。</param>
    /// <param name="band">已准备的报表带。</param>
    /// <param name="view">所属物理页码和可选预览配置。</param>
    private static void AppendBand(StringBuilder builder, LayoutBand band, (int Page, HtmlPreviewInteraction? Interaction) view)
    {
        builder.Append("<div class=\"report-band\"");
        if (view.Interaction?.GroupLevel is { } resolveLevel)
        {
            builder.Append($" data-ar-band=\"{band.Kind}\"");
            if (band.Kind == ReportBandKind.GroupHeader && resolveLevel(band) is int level && level >= 0)
                builder.Append(CultureInfo.InvariantCulture, $" data-ar-level=\"{level}\"");
        }
        builder.Append(" style=\"");
        AppendBounds(builder, band.Bounds);
        builder.AppendLine("\">");

        foreach (LayoutComponent component in band.Components)
        {
            AppendComponent(builder, component, view, (band.Bounds.Left, band.Bounds.Top));
        }

        builder.AppendLine("</div>");
    }

    /// <summary>输出可见组件及其操作标记，明细链接只能使用当前预览签发的命令。</summary>
    /// <param name="builder">当前 HTML 正文。</param>
    /// <param name="component">已经求值的组件。</param>
    /// <param name="view">所属物理页码和可选预览配置。</param>
    /// <param name="parent">从纸面绝对坐标扣除的父带原点，容器内的局部坐标保持不变。</param>
    private static void AppendComponent(StringBuilder builder, LayoutComponent component,
        (int Page, HtmlPreviewInteraction? Interaction) view, (double Left, double Top) parent = default)
    {
        if (!component.IsVisible)
        {
            return;
        }

        string cssClass = component.ComponentKind switch
        {
            "TextObject" => "text-object",
            "CellularTextObject" => "cellular-text-object",
            "ZipCodeObject" => "zipcode-object",
            "PictureObject" => "picture-object",
            "TableObject" => "table-object",
            "BarcodeObject" => "barcode-object",
            "ChartObject" => "chart-object",
            "SubreportObject" => "subreport-object",
            "ShapeObject" => "shape-object",
            "LineObject" => "line-object",
            "CheckBoxObject" => "checkbox-object",
            "RichTextObject" => "richtext-object",
            "ContainerObject" => "container-object",
            _ => "unknown-object",
        };

        string idAttr = !string.IsNullOrWhiteSpace(component.Bookmark)
            ? $" id=\"bookmark-{Encode(component.Bookmark.Trim())}\" data-bookmark=\"{Encode(component.Bookmark.Trim())}\""
            : string.Empty;
        string printAttr = component.Printable ? string.Empty : " data-printable=\"false\"";
        builder.Append($"<div{idAttr}{printAttr}");
        // 仅授权预览分配点击命令，目标路径、参数名和行值不能用作浏览器提交内容。
        if (component.HyperlinkKind is ReportHyperlinkKind.DetailReport or ReportHyperlinkKind.DetailPage &&
            view.Interaction?.DetailCommand?.Invoke(view.Page, component) is { Length: > 0 } command)
            builder.Append($" data-ar-detail=\"{Encode(command)}\" role=\"button\" tabindex=\"0\" title=\"查看明细\"");
        builder.Append($" class=\"report-component {cssClass}\" style=\"");
        // 顶层布局是页面绝对坐标，但HTML嵌在带内；只扣带原点一次。容器/子报表孩子本来就是局部坐标，保持缺省0。
        AppendBounds(builder, component.Bounds with { Left = component.Bounds.Left - parent.Left, Top = component.Bounds.Top - parent.Top });
        AppendConditionalStyle(builder, component);
        builder.Append("\">");
        string? href = ResolveSafeHyperlinkHref(component);
        if (href is not null)
        {
            string target = component.HyperlinkOpenInNewTab ? " target=\"_blank\" rel=\"noopener noreferrer\"" : string.Empty;
            builder.Append($"<a class=\"report-hyperlink\" href=\"{Encode(href)}\"{target}>");
        }
        AppendComponentContent(builder, component, view);
        if (href is not null)
        {
            builder.Append("</a>");
        }
        builder.AppendLine("</div>");
    }

    private static string? ResolveSafeHyperlinkHref(LayoutComponent component)
    {
        if (component.HyperlinkKind == ReportHyperlinkKind.None || string.IsNullOrWhiteSpace(component.HyperlinkValue))
        {
            return null;
        }

        string value = component.HyperlinkValue.Trim();
        return component.HyperlinkKind switch
        {
            ReportHyperlinkKind.PageNumber when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int page) && page > 0 => $"#page-{page}",
            ReportHyperlinkKind.Bookmark => $"#bookmark-{value}",
            ReportHyperlinkKind.Url => ReportLinkTarget.ResolveUrl(component.HyperlinkValue),
            _ => null,
        };
    }

    private static void AppendConditionalStyle(StringBuilder builder, LayoutComponent component)
    {
        if (!string.IsNullOrWhiteSpace(component.Foreground)) builder.Append($"color:{EncodeColor(component.Foreground)};");
        if (!string.IsNullOrWhiteSpace(component.Background)) builder.Append($"background-color:{EncodeColor(component.Background)};");
        if (component.FontSize is double fontSize) builder.Append($"font-size:{fontSize.ToString(System.Globalization.CultureInfo.InvariantCulture)}pt;");
        if (!string.IsNullOrWhiteSpace(component.FontFamily) && IsSafeFontFamily(component.FontFamily)) builder.Append($"font-family:'{System.Net.WebUtility.HtmlEncode(component.FontFamily)}';");
        if (component.Bold) builder.Append("font-weight:bold;");
        if (component.Italic) builder.Append("font-style:italic;");
        if (component.Content is TextLayoutContent { IsCellular: true } text)
        {
            if (!text.WordWrap) builder.Append("white-space:pre;");
            if (text.Angle != 0) builder.Append($"transform:rotate({text.Angle.ToString(CultureInfo.InvariantCulture)}deg);transform-origin:center;");
            AppendTextLineHeight(builder, text);
            if (text.Trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord) builder.Append("overflow:hidden;text-overflow:ellipsis;");
            else if (text.Trimming is TextTrimming.Character or TextTrimming.Word) builder.Append("overflow:hidden;");
        }
        AppendBorderStyle(builder, component);
        if (component.Content is LineLayoutContent) builder.Append("overflow:visible;");
        if (component.Content is TableLayoutContent table && WebMarkup.HtmlTableBorderMarkup.Required(table, component)) builder.Append("overflow:visible;");
    }
    /// <summary>先清除组件类型的演示边框，再仅绘制模型选边；表格仍由单元格独立四边负责。</summary>
    /// <param name="builder">组件内联CSS缓冲区。</param>
    /// <param name="component">准备组件的边线选择、像素宽度和颜色，只读不修改。</param>
    private static void AppendBorderStyle(StringBuilder builder, LayoutComponent component)
    {
        if (component.Content is TableLayoutContent) return;
        // 未指定边不能继续继承picture/barcode/chart/subreport类中的占位框，None也必须显式覆盖。
        builder.Append("border:none;");
        if (component.BorderLines == ReportBorderLines.None) return;
        string width = GetCssBorderWidth(component.BorderWidth);
        string color = EncodeColor(component.BorderColor);
        if (component.BorderLines.HasFlag(ReportBorderLines.Left)) builder.Append($"border-left:{width}px solid {color};");
        if (component.BorderLines.HasFlag(ReportBorderLines.Top)) builder.Append($"border-top:{width}px solid {color};");
        if (component.BorderLines.HasFlag(ReportBorderLines.Right)) builder.Append($"border-right:{width}px solid {color};");
        if (component.BorderLines.HasFlag(ReportBorderLines.Bottom)) builder.Append($"border-bottom:{width}px solid {color};");
        builder.Append("box-sizing:border-box;");
    }

    /// <summary>根据内容类型输出组件，并将预览配置传入内嵌组件。</summary>
    /// <param name="builder">当前 HTML 正文。</param>
    /// <param name="component">已通过可见性判断的组件。</param>
    /// <param name="view">所属物理页码和可选预览配置。</param>
    private static void AppendComponentContent(StringBuilder builder, LayoutComponent component, (int Page, HtmlPreviewInteraction? Interaction) view)
    {
        switch (component.Content)
        {
            case TextLayoutContent text:
                if (text.IsCellular) AppendCellularText(builder, text, component);
                else AppendTextLayer(builder, text);
                break;
            case ZipCodeLayoutContent zipCode:
                AppendZipCode(builder, zipCode);
                break;
            case PictureLayoutContent picture:
                AppendPicture(builder, picture);
                break;
            case TableLayoutContent table:
                AppendTable(builder, table, component);
                break;
            case BarcodeLayoutContent barcode:
                AppendBarcode(builder, barcode, component);
                break;
            case RfidLayoutContent rfid:
                builder.Append("<span class=\"report-rfid\" style=\"display:flex;align-items:center;justify-content:center;width:100%;height:100%;box-sizing:border-box;border:1px dashed #39748b;color:#16485d;background:#edf8fc\">")
                    .Append(System.Net.WebUtility.HtmlEncode(rfid.PreviewText)).Append("</span>");
                break;
            case ChartLayoutContent chart:
                AppendChart(builder, chart);
                break;
            case SubreportLayoutContent subreport:
                AppendSubreport(builder, subreport, view);
                break;
            case ShapeLayoutContent shape:
                string shapeElement = shape.Kind switch
                {
                    ShapeKind.Polyline => $"polyline points='{ShapeGeometry.ToSvgPoints(shape.Points)}'",
                    ShapeKind.Polygon => $"polygon points='{ShapeGeometry.ToSvgPoints(shape.Points)}'",
                    ShapeKind.Ellipse => "ellipse cx='50' cy='50' rx='49' ry='49'",
                    ShapeKind.Triangle => "polygon points='50,1 99,99 1,99'",
                    ShapeKind.Diamond => "polygon points='50,1 99,50 50,99 1,50'",
                    _ => $"rect x='1' y='1' width='98' height='98' rx='{(shape.Kind == ShapeKind.RoundedRectangle ? 10 : 0)}'",
                };
                builder.Append($"<svg width=\"100%\" height=\"100%\" viewBox=\"0 0 100 100\" preserveAspectRatio=\"none\"><{shapeElement} fill=\"{EncodeColor(shape.FillColor ?? "none")}\" stroke=\"{EncodeColor(shape.StrokeColor)}\" stroke-width=\"{ReportUnitConverter.PointsToPixels(Math.Max(.1, shape.StrokeWidth)).ToString(CultureInfo.InvariantCulture)}\" vector-effect=\"non-scaling-stroke\"/></svg>");
                break;
            case LineLayoutContent line:
                // 使用实际像素位移判断方向。零宽或零高的组件仍需要非空 SVG 视口显示笔画及线帽。
                builder.Append("<svg width=\"1\" height=\"1\" style=\"position:absolute;left:0;top:0;overflow:visible\">");
                builder.Append(LineSvgMarkup.Build(line, 0, 0, LayoutUnitConverter.MillimetersToPixels(component.Bounds.Width),
                    LayoutUnitConverter.MillimetersToPixels(component.Bounds.Height)));
                builder.Append("</svg>");
                break;
            case CheckBoxLayoutContent checkBox:
                builder.Append("<span class=\"checkbox-symbol\" style=\"color:");
                builder.Append(EncodeColor(checkBox.CheckColor));
                builder.Append(";font-weight:");
                builder.Append(Math.Round(300 + (Math.Clamp(checkBox.CheckWidthRatio, .2, 2) * 300)).ToString(CultureInfo.InvariantCulture));
                builder.Append("\">");
                builder.Append(Encode(CheckBoxSymbolFormatter.GetSymbol(checkBox)));
                builder.Append("</span> ");
                builder.Append(Encode(checkBox.Text));
                break;
            case RichTextLayoutContent richText:
                if (richText.IsRtf && richText.ConvertRichText) AppendRtfRuns(builder, richText);
                else if (richText.IsRtf) builder.Append(Encode(RichTextPlainTextConverter.ToPlainText(richText)));
                else builder.Append(richText.IsHtml ? SanitizeBasicHtml(richText.Content) : Encode(richText.Content));
                break;
            case ContainerLayoutContent container:
                foreach (LayoutComponent child in container.Components) AppendComponent(builder, child, view);
                break;
        }
    }

    /// <summary>普通文字使用独立全尺寸视口旋转，两轴对齐作用于整个行块；外层继续固定裁剪、底色和框。</summary>
    private static void AppendTextLayer(StringBuilder builder, TextLayoutContent text)
    {
        string vertical = text.VerticalAlignment switch { TextVerticalAlignment.Center => "center", TextVerticalAlignment.Bottom => "flex-end", _ => "flex-start" };
        string horizontal = text.HorizontalAlignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "right", _ => "left" };
        builder.Append($"<div class=\"report-text-viewport\" style=\"position:absolute;inset:0;display:flex;flex-direction:column;justify-content:{vertical};");
        if (text.Padding is ReportPadding padding)
            builder.Append(FormattableString.Invariant($"box-sizing:border-box;padding:{padding.Top:0.###}mm {padding.Right:0.###}mm {padding.Bottom:0.###}mm {padding.Left:0.###}mm;"));
        if (text.Angle != 0) builder.Append($"transform:rotate({text.Angle.ToString(CultureInfo.InvariantCulture)}deg);transform-origin:center;");
        // 行块不能被flex压缩，否则多行居中/靠底会错误改变自然高度；裁剪由固定组件承担。
        bool wrap = text.WordWrap && text.MeasuredLines is null;
        builder.Append($"\"><div class=\"report-text-lines\" style=\"width:100%;flex-shrink:0;text-align:{horizontal};white-space:{(wrap ? "pre-wrap" : "pre")};");
        AppendTextLineHeight(builder, text);
        if (text.Underline && !text.IsCellular) builder.Append("text-decoration:underline;text-decoration-skip-ink:none;");
        if (text.Trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord) builder.Append("overflow:hidden;text-overflow:ellipsis;");
        else if (text.Trimming is TextTrimming.Character or TextTrimming.Word) builder.Append("overflow:hidden;");
        string display = text.MeasuredLines is { } lines ? string.Join("\n", lines) : text.Text;
        builder.Append($"\">{Encode(display)}</div></div>");
    }

    private static void AppendTextLineHeight(StringBuilder builder, TextLayoutContent text)
    {
        if (text.FixedLineHeight > 0) builder.Append(FormattableString.Invariant($"line-height:{text.FixedLineHeight:0.###}mm;"));
        else if (text.LineHeight > 0) builder.Append($"line-height:{text.LineHeight.ToString(CultureInfo.InvariantCulture)};");
    }

    /// <summary>输出带 FastReport 缩放、旋转、透明、灰度、平铺和内边距语义的安全图片。</summary>
    private static void AppendPicture(StringBuilder builder, PictureLayoutContent picture)
    {
        string effectiveSource = PictureImageProcessor.ApplyTransparentColor(picture.Source, picture.TransparentColor);
        bool safeSource = effectiveSource.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
            || Uri.TryCreate(effectiveSource, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https";
        if (!safeSource)
        {
            if (picture.ShowErrorImage) builder.Append("<span class=\"picture-error\">▧ ").Append(Encode(picture.Source)).Append("</span>");
            return;
        }

        string source = Encode(effectiveSource);
        string opacity = (1 - Math.Clamp(picture.Transparency, 0, 1)).ToString("0.###", CultureInfo.InvariantCulture);
        string filter = picture.Grayscale ? "grayscale(1)" : "none";
        string padding = FormattableString.Invariant($"{picture.PaddingTop:0.###}mm {picture.PaddingRight:0.###}mm {picture.PaddingBottom:0.###}mm {picture.PaddingLeft:0.###}mm");
        string clipPath = picture.Shape switch
        {
            PictureShape.RoundRectangle => "inset(0 round 10%)",
            PictureShape.Ellipse => "ellipse(50% 50% at 50% 50%)",
            PictureShape.Triangle => "polygon(50% 0,100% 100%,0 100%)",
            PictureShape.Diamond => "polygon(50% 0,100% 50%,50% 100%,0 50%)",
            _ => "none",
        };
        string objectPosition = picture.ImageAlign switch
        {
            PictureImageAlign.Top_Center => "center top",
            PictureImageAlign.Top_Right => "right top",
            PictureImageAlign.Center_Left => "left center",
            PictureImageAlign.Center_Center => "center center",
            PictureImageAlign.Center_Right => "right center",
            PictureImageAlign.Bottom_Left => "left bottom",
            PictureImageAlign.Bottom_Center => "center bottom",
            PictureImageAlign.Bottom_Right => "right bottom",
            _ => "left top",
        };
        if (picture.Tile)
        {
            builder.Append($"<span class=\"picture-tile\" style=\"display:block;width:100%;height:100%;box-sizing:border-box;padding:{padding};clip-path:{clipPath};opacity:{opacity};filter:{filter};transform:rotate({picture.Angle}deg);transform-origin:center;background-image:url(&quot;{source}&quot;);background-repeat:repeat\"></span>");
            return;
        }

        string objectFit = picture.SizeMode switch
        {
            PictureSizeMode.Normal => "none",
            PictureSizeMode.Stretch => "fill",
            PictureSizeMode.Cover => "cover",
            _ => "contain",
        };
        builder.Append($"<img class=\"picture-content\" src=\"{source}\" alt=\"\" style=\"display:block;width:100%;height:100%;box-sizing:border-box;padding:{padding};object-fit:{objectFit};object-position:{objectPosition};clip-path:{clipPath};opacity:{opacity};filter:{filter};transform:rotate({picture.Angle}deg);transform-origin:center\"/>");
    }

    /// <summary>把布局层确定的邮编线段输出为安全内联 SVG，不在 HTML 端重新解释数字。</summary>
    private static void AppendZipCode(StringBuilder builder, ZipCodeLayoutContent content)
    {
        builder.Append("<svg class=\"zipcode-grid\" width=\"100%\" height=\"100%\" viewBox=\"0 0 100 100\" preserveAspectRatio=\"none\">");
        double maximumX = content.Segments.Select(segment => segment.Right).DefaultIfEmpty(1).Max();
        double maximumY = content.Segments.Select(segment => segment.Bottom).DefaultIfEmpty(1).Max();
        foreach (ZipCodeLayoutStroke stroke in content.Strokes)
        {
            string cssClass = stroke.Kind switch { ZipCodeStrokeKind.Grid => "zipcode-grid-line", ZipCodeStrokeKind.Marker => "zipcode-marker", _ => "zipcode-digit" };
            string opacity = stroke.Kind == ZipCodeStrokeKind.Grid ? ".38" : "1";
            builder.Append($"<line class=\"{cssClass}\" x1=\"{stroke.X1 / maximumX * 100:0.###}\" y1=\"{stroke.Y1 / maximumY * 100:0.###}\" x2=\"{stroke.X2 / maximumX * 100:0.###}\" y2=\"{stroke.Y2 / maximumY * 100:0.###}\" stroke=\"currentColor\" stroke-width=\"{Math.Max(.35, stroke.Width / Math.Max(maximumX, maximumY) * 100):0.###}\" opacity=\"{opacity}\" vector-effect=\"non-scaling-stroke\"/>");
        }
        builder.Append("</svg>");
    }

    /// <summary>按布局层给出的确定矩形输出逐字符格阵，不在 HTML 端重新计算容量。</summary>
    /// <summary>按共享逐字符几何输出独立全框，字体沿用组件，边框色和像素线宽显式保留。</summary>
    private static void AppendCellularText(StringBuilder builder, TextLayoutContent content, LayoutComponent component)
    {
        string width = GetCssBorderWidth(component.BorderWidth);
        string color = EncodeColor(component.BorderColor);
        builder.Append("<div class=\"cellular-grid\" style=\"position:relative;width:100%;height:100%\">");
        foreach (CellularTextLayoutCell cell in content.Cells)
        {
            builder.Append($"<span class=\"cellular-cell\" style=\"position:absolute;box-sizing:border-box;border:{width}px solid {color};display:flex;align-items:center;justify-content:center;");
            AppendBounds(builder, cell.Bounds);
            builder.Append("\">").Append(Encode(cell.Text)).Append("</span>");
        }
        builder.Append("</div>");
    }

    /// <summary>把共享 RTF Run 写成仅含确定样式的安全 span，不执行原始 RTF 或任意 CSS。</summary>
    private static void AppendRtfRuns(StringBuilder builder, RichTextLayoutContent content)
    {
        if (content.MeasuredLines is { } lines)
        {
            // 视觉行已经在布局确定；固定其毫米行框，不能再次由浏览器的normal行距/自动折行改变分页高度。
            foreach (var line in lines)
            {
                string height = line.Height.ToString("0.########", CultureInfo.InvariantCulture);
                builder.Append("<span class=\"rtf-measured-line\" style=\"display:block;white-space:pre;overflow:hidden;height:")
                    .Append(height).Append("mm;line-height:").Append(height).Append("mm\">");
                AppendRtfRunContent(builder, line.Runs.Select(run => run.Text.Contains('\t')
                    ? run.WithText(run.Text.Replace("\t", "    ", StringComparison.Ordinal)) : run));
                builder.Append("</span>");
            }
            return;
        }
        AppendRtfRunContent(builder, RichTextPlainTextConverter.GetRtfDisplayRuns(content));
    }

    /// <summary>字符样式输出复用于原始RTF和已测量行，保留既有字体/颜色安全约束。</summary>
    private static void AppendRtfRunContent(StringBuilder builder, IEnumerable<RichTextLayoutRun> runs)
    {
        foreach (RichTextLayoutRun run in runs)
        {
            List<string> styles = [];
            if (run.Bold) styles.Add("font-weight:700");
            if (run.Italic) styles.Add("font-style:italic");
            if (run.Underline) styles.Add("text-decoration:underline");
            if (run.FontSize is > 0) styles.Add($"font-size:{run.FontSize.Value.ToString("0.###", CultureInfo.InvariantCulture)}pt");
            if (!string.IsNullOrWhiteSpace(run.FontFamily) && IsSafeFontFamily(run.FontFamily)) styles.Add($"font-family:'{WebUtility.HtmlEncode(run.FontFamily)}'");
            if (!string.IsNullOrWhiteSpace(run.Foreground)) styles.Add($"color:{EncodeColor(run.Foreground)}");
            if (run.Background?.Trim() is { Length: 5 or 7 or 9 } background && background[0] == '#' && background.Skip(1).All(Uri.IsHexDigit))
                styles.Add($"background-color:{EncodeColor(background)}");
            if (styles.Count == 0) builder.Append(Encode(run.Text));
            else builder.Append("<span style=\"").Append(string.Join(';', styles)).Append("\">").Append(Encode(run.Text)).Append("</span>");
        }
    }

    /// <summary>限制 RTF 字体族只包含字体名称常用字符，避免把模板内容拼成任意 CSS。</summary>
    private static bool IsSafeFontFamily(string value) => value.Length <= 128
        && value.All(character => char.IsLetterOrDigit(character) || character is ' ' or '-' or '_' or ',' or '.');

    /// <summary>消费已准备模块和组件前景；未配置底色保留旧白底，显式底色只由外层CSS绘制一次。</summary>
    /// <param name="builder">当前页面标记缓冲区。</param>
    /// <param name="barcode">已经编码的模块及说明；只读，不重新取数或编码。</param>
    /// <param name="component">准备组件颜色，空前景保持原HTML的#111默认。</param>
    /// <exception cref="ReportRenderingException">矩阵或相对宽度违反共享模块契约。</exception>
    private static void AppendBarcode(StringBuilder builder, BarcodeLayoutContent barcode, LayoutComponent component)
    {
        double totalWidth;
        try { totalWidth = BarcodeModuleMetrics.GetTotalWidth(barcode); }
        catch (InvalidDataException error) { throw new ReportRenderingException(error.Message); }
        if (barcode.Modules.Count == 0)
        {
            builder.Append(Encode(barcode.DiagnosticMessage ?? barcode.Value));
            return;
        }

        string color = EncodeColor(string.IsNullOrWhiteSpace(component.Foreground) ? "#111" : component.Foreground);
        // 外层组件已经铺满显式背景；重复画半透明底色会加深alpha，固定白底则会遮住它。
        bool useDefaultBackground = string.IsNullOrWhiteSpace(component.Background);
        if (barcode.MatrixSize > 0)
        {
            AppendMatrixBarcode(builder, barcode, color, useDefaultBackground);
            return;
        }

        builder.Append("<svg viewBox=\"0 0 ");
        builder.Append(totalWidth.ToString("R", CultureInfo.InvariantCulture));
        builder.Append(" 64\" preserveAspectRatio=\"none\"");
        // 模块继续用相对权重视口，说明区则按物理14磅预留；短组件的模块区不能变成负高度。
        if (barcode.ShowText) builder.Append(" style=\"height:max(0px,calc(100% - 14pt));\"");
        builder.Append(" role=\"img\" aria-label=\"");
        builder.Append(Encode($"{barcode.Kind} {barcode.Value}"));
        builder.Append("\">");
        if (useDefaultBackground) builder.Append("<rect width=\"100%\" height=\"100%\" fill=\"#fff\"/>");

        double position = 0;
        for (int index = 0; index < barcode.Modules.Count; index++)
        {
            double moduleWidth = BarcodeModuleMetrics.GetWidth(barcode, index), left = position; position += moduleWidth;
            if (!barcode.Modules[index])
            {
                continue;
            }

            builder.Append("<rect x=\"");
            builder.Append(left.ToString("R", CultureInfo.InvariantCulture));
            builder.Append("\" y=\"2\" width=\""); builder.Append(moduleWidth.ToString("R", CultureInfo.InvariantCulture)); builder.Append("\" height=\"");
            builder.Append("60");
            builder.Append("\" fill=\"").Append(color).Append("\"/>");
        }

        if (!string.IsNullOrWhiteSpace(barcode.DiagnosticMessage))
        {
            builder.Append("<title>");
            builder.Append(Encode(barcode.DiagnosticMessage));
            builder.Append("</title>");
        }

        builder.Append("</svg>");
        if (barcode.ShowText) AppendBarcodeCaption(builder, barcode.Value, component, color);
    }

    /// <summary>用独立的未缩放SVG视口输出说明，明确磅字号不受模块权重、宽高或长宽比拉伸。</summary>
    /// <param name="builder">当前条码组件的缓冲区，说明与模块SVG为同级。</param>
    /// <param name="value">已准备说明原文，仍须进行标记转义。</param>
    /// <param name="component">只读字体快照；空或无效字号沿默认10磅，粗斜体明确输出。</param>
    /// <param name="color">已转换并转义的网页前景色。</param>
    private static void AppendBarcodeCaption(StringBuilder builder, string value, LayoutComponent component, string color)
    {
        double size = component.FontSize is double declared && double.IsFinite(declared) && declared > 0 ? declared : 10;
        // 不设viewBox：SVG用户坐标直接对应CSS像素，pt仍由浏览器按绝对长度单位解释。
        builder.Append("<svg class=\"barcode-caption\" aria-hidden=\"true\" style=\"position:absolute;left:0;bottom:0;width:100%;height:min(100%,14pt);overflow:hidden;\">");
        builder.Append($"<text x=\"50%\" y=\"1\" text-anchor=\"middle\" dominant-baseline=\"hanging\" xml:space=\"preserve\" font-size=\"{size.ToString("R", CultureInfo.InvariantCulture)}pt\" font-family=\"{Encode(component.FontFamily ?? "Microsoft YaHei")}\" font-weight=\"{(component.Bold ? "bold" : "normal")}\" font-style=\"{(component.Italic ? "italic" : "normal")}\" fill=\"{color}\">");
        builder.Append(Encode(value)).Append("</text></svg>");
    }

    /// <summary>按准备矩阵原样写出方形模块，沿用一维路径已经编码的网页颜色及底色选择。</summary>
    /// <param name="builder">当前组件的标记缓冲区。</param>
    /// <param name="barcode">已经过共享模块契约检查的行优先矩阵。</param>
    /// <param name="color">已经转换通道并HTML转义的前景色。</param>
    /// <param name="useDefaultBackground">未配置组件背景时绘制旧白底；显式背景由外层CSS负责。</param>
    private static void AppendMatrixBarcode(StringBuilder builder, BarcodeLayoutContent barcode, string color, bool useDefaultBackground)
    {
        int size = barcode.MatrixSize;
        builder.Append("<svg viewBox=\"0 0 ");
        builder.Append(size.ToString(CultureInfo.InvariantCulture));
        builder.Append(' ');
        builder.Append(barcode.MatrixRows.ToString(CultureInfo.InvariantCulture));
        builder.Append("\" preserveAspectRatio=\"xMidYMid meet\" role=\"img\" aria-label=\"");
        builder.Append(Encode($"{barcode.Kind} {barcode.Value}"));
        builder.Append("\">");
        if (useDefaultBackground) builder.Append("<rect width=\"100%\" height=\"100%\" fill=\"#fff\"/>");

        for (int row = 0; row < barcode.MatrixRows; row++)
        {
            for (int column = 0; column < size; column++)
            {
                int index = (row * size) + column;

                if (index >= barcode.Modules.Count || !barcode.Modules[index])
                {
                    continue;
                }

                builder.Append("<rect x=\"");
                builder.Append(column.ToString(CultureInfo.InvariantCulture));
                builder.Append("\" y=\"");
                builder.Append(row.ToString(CultureInfo.InvariantCulture));
                builder.Append("\" width=\"1\" height=\"1\" fill=\"").Append(color).Append("\"/>");
            }
        }

        builder.Append("</svg>");
    }

    private static void AppendChart(StringBuilder builder, ChartLayoutContent chart)
    {
        IReadOnlyList<ChartLayoutSeries> series = GetEffectiveChartSeries(chart);
        builder.Append("<svg viewBox=\"0 0 100 60\" preserveAspectRatio=\"none\" role=\"img\" aria-label=\"");
        builder.Append(Encode(chart.Title));
        builder.Append("\"><rect width=\"100\" height=\"60\" fill=\"#fff\"/><text x=\"4\" y=\"8\" font-size=\"5\" fill=\"#1f2328\">");
        builder.Append(Encode(chart.Title));
        builder.Append("</text>");
        if (series.Count == 0)
        {
            builder.Append("<text x=\"50\" y=\"32\" text-anchor=\"middle\" font-size=\"5\" fill=\"#57606a\">");
            builder.Append(Encode(chart.DiagnosticMessage ?? "无图表数据"));
            builder.Append("</text></svg>");
            return;
        }

        if (chart.Kind == ChartKind.Pie) AppendPieChart(builder, series[0].Points);
        else if (chart.Kind == ChartKind.Doughnut) AppendDoughnutChart(builder, series[0].Points);
        else if (chart.Kind == ChartKind.Radar) AppendRadarChart(builder, series);
        else if (chart.Kind == ChartKind.StackedBar) AppendStackedBarChart(builder, series);
        else if (chart.Kind == ChartKind.HorizontalBar) AppendHorizontalBarChart(builder, series);
        else
        {
            ChartLayoutSeries[] areas = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Area).ToArray();
            ChartLayoutSeries[] bars = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Bar).ToArray();
            ChartLayoutSeries[] lines = series.Where(item => GetSeriesKind(item, chart.Kind) == ChartKind.Line).ToArray();
            if (areas.Length > 0) AppendAreaChart(builder, areas);
            if (bars.Length > 0) AppendBarChart(builder, bars);
            if (lines.Length > 0) AppendLineChart(builder, lines);
        }
        builder.Append("</svg>");
    }

    /// <summary>返回系列覆盖类型；饼图与其他无法组合的类型继续使用图表根类型。</summary>
    private static ChartKind GetSeriesKind(ChartLayoutSeries series, ChartKind chartKind) => series.Kind is ChartKind.Bar or ChartKind.Line or ChartKind.Area ? series.Kind.Value : chartKind;

    /// <summary>返回新布局中的命名系列；旧布局只有 Points 时包装为单系列继续渲染。</summary>
    private static IReadOnlyList<ChartLayoutSeries> GetEffectiveChartSeries(ChartLayoutContent chart)
    {
        ChartLayoutSeries[] declared = chart.Series.Where(series => series.Points.Count > 0).ToArray();
        return declared.Length > 0 ? declared : chart.Points.Count == 0 ? [] : [new ChartLayoutSeries { Name = chart.Title, Points = chart.Points }];
    }

    private static void AppendBarChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int categoryCount = series.Max(item => item.Points.Count);
        double categoryWidth = 84.0 / Math.Max(1, categoryCount);
        double barWidth = Math.Max(1, (categoryWidth - 2) / series.Count);
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            string color = GetSeriesColor(item, seriesIndex);
            for (int pointIndex = 0; pointIndex < item.Points.Count; pointIndex++)
            {
                double height = Math.Abs(item.Points[pointIndex].Value) / maximum * 38;
                double x = 8 + (pointIndex * categoryWidth) + 1 + (seriesIndex * barWidth);
                builder.Append($"<rect x=\"{FormatSvgNumber(x)}\" y=\"{FormatSvgNumber(54 - height)}\" width=\"{FormatSvgNumber(Math.Max(.8, barWidth - .6))}\" height=\"{FormatSvgNumber(height)}\" fill=\"{EncodeColor(color)}\"/>");
            }
        }
    }

    private static void AppendLineChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            List<string> coordinates = [];
            for (int index = 0; index < item.Points.Count; index++)
            {
                double x = item.Points.Count == 1 ? 50 : 8 + (index * 84.0 / (item.Points.Count - 1));
                double y = 54 - (Math.Abs(item.Points[index].Value) / maximum * 38);
                coordinates.Add($"{FormatSvgNumber(x)},{FormatSvgNumber(y)}");
            }
            string color = GetSeriesColor(item, seriesIndex);
            builder.Append($"<polyline points=\"{string.Join(" ", coordinates)}\" fill=\"none\" stroke=\"{EncodeColor(color)}\" stroke-width=\"1.5\"/>");
            if (!string.IsNullOrWhiteSpace(item.MarkerStyle) && !string.Equals(item.MarkerStyle, "None", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string coordinate in coordinates) AppendChartMarker(builder, coordinate, color, item.MarkerStyle);
            }
        }
    }

    private static void AppendAreaChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        for (int seriesIndex = 0; seriesIndex < series.Count; seriesIndex++)
        {
            ChartLayoutSeries item = series[seriesIndex];
            List<string> lineCoords = [];
            for (int index = 0; index < item.Points.Count; index++)
            {
                double x = item.Points.Count == 1 ? 50 : 8 + (index * 84.0 / (item.Points.Count - 1));
                double y = 54 - (Math.Abs(item.Points[index].Value) / maximum * 38);
                lineCoords.Add($"{FormatSvgNumber(x)},{FormatSvgNumber(y)}");
            }
            string color = EncodeColor(GetSeriesColor(item, seriesIndex));
            double firstX = item.Points.Count == 1 ? 50 : 8;
            double lastX = item.Points.Count == 1 ? 50 : 92;
            string polygon = $"{FormatSvgNumber(firstX)},54 {string.Join(" ", lineCoords)} {FormatSvgNumber(lastX)},54";
            builder.Append($"<polygon points=\"{polygon}\" fill=\"{color}\" fill-opacity=\"0.28\"/>");
            builder.Append($"<polyline points=\"{string.Join(" ", lineCoords)}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\"/>");
        }
    }

    private static void AppendStackedBarChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        int categoryCount = series.Max(item => item.Points.Count);
        double[] totals = new double[categoryCount];
        for (int c = 0; c < categoryCount; c++)
        {
            totals[c] = series.Sum(s => c < s.Points.Count ? Math.Abs(s.Points[c].Value) : 0);
        }
        double maximum = Math.Max(1, totals.DefaultIfEmpty(1).Max());
        double categoryWidth = 84.0 / Math.Max(1, categoryCount);
        double barWidth = Math.Max(1.2, categoryWidth - 3);
        double[] baseline = new double[categoryCount];
        for (int s = 0; s < series.Count; s++)
        {
            string color = EncodeColor(GetSeriesColor(series[s], s));
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                double h = Math.Abs(series[s].Points[c].Value) / maximum * 38;
                double y = 54 - baseline[c] - h;
                double x = 8 + (c * categoryWidth) + 1.5;
                builder.Append($"<rect x=\"{FormatSvgNumber(x)}\" y=\"{FormatSvgNumber(y)}\" width=\"{FormatSvgNumber(barWidth)}\" height=\"{FormatSvgNumber(h)}\" fill=\"{color}\"/>");
                baseline[c] += h;
            }
        }
    }

    private static void AppendHorizontalBarChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        int categoryCount = series.Max(item => item.Points.Count);
        double categoryHeight = 38.0 / Math.Max(1, categoryCount);
        double barHeight = Math.Max(1, (categoryHeight - 1.5) / series.Count);
        for (int s = 0; s < series.Count; s++)
        {
            string color = EncodeColor(GetSeriesColor(series[s], s));
            for (int c = 0; c < series[s].Points.Count; c++)
            {
                double w = Math.Abs(series[s].Points[c].Value) / maximum * 84;
                double y = 14 + (c * categoryHeight) + (s * barHeight);
                builder.Append($"<rect x=\"8\" y=\"{FormatSvgNumber(y)}\" width=\"{FormatSvgNumber(w)}\" height=\"{FormatSvgNumber(Math.Max(.8, barHeight - .4))}\" fill=\"{color}\"/>");
            }
        }
    }

    private static void AppendDoughnutChart(StringBuilder builder, IReadOnlyList<ChartLayoutPoint> points)
    {
        AppendPieChart(builder, points);
        builder.Append("<circle cx=\"50\" cy=\"34\" r=\"9\" fill=\"#fff\"/>");
    }

    private static void AppendRadarChart(StringBuilder builder, IReadOnlyList<ChartLayoutSeries> series)
    {
        int axes = Math.Max(3, series.Max(item => item.Points.Count));
        double maximum = Math.Max(1, series.SelectMany(item => item.Points).Max(point => Math.Abs(point.Value)));
        const double cx = 50, cy = 34, radius = 19;
        for (int ring = 1; ring <= 3; ring++)
        {
            double r = radius * ring / 3.0;
            List<string> ringPts = [];
            for (int i = 0; i < axes; i++)
            {
                double angle = -Math.PI / 2 + (2 * Math.PI * i / axes);
                ringPts.Add($"{FormatSvgNumber(cx + Math.Cos(angle) * r)},{FormatSvgNumber(cy + Math.Sin(angle) * r)}");
            }
            builder.Append($"<polygon points=\"{string.Join(" ", ringPts)}\" fill=\"none\" stroke=\"#d0d7de\" stroke-width=\"0.4\"/>");
        }
        for (int s = 0; s < series.Count; s++)
        {
            string color = EncodeColor(GetSeriesColor(series[s], s));
            List<string> pts = [];
            for (int i = 0; i < axes; i++)
            {
                double val = i < series[s].Points.Count ? Math.Abs(series[s].Points[i].Value) : 0;
                double r = (val / maximum) * radius;
                double angle = -Math.PI / 2 + (2 * Math.PI * i / axes);
                pts.Add($"{FormatSvgNumber(cx + Math.Cos(angle) * r)},{FormatSvgNumber(cy + Math.Sin(angle) * r)}");
            }
            builder.Append($"<polygon points=\"{string.Join(" ", pts)}\" fill=\"{color}\" fill-opacity=\"0.25\" stroke=\"{color}\" stroke-width=\"1\"/>");
        }
    }

    /// <summary>把 FastReport 常用折线标记输出为轻量 SVG；未知样式安全回退为圆点。</summary>
    private static void AppendChartMarker(StringBuilder builder, string coordinate, string color, string markerStyle)
    {
        string[] parts = coordinate.Split(',');
        double x = double.Parse(parts[0], CultureInfo.InvariantCulture);
        double y = double.Parse(parts[1], CultureInfo.InvariantCulture);
        string encodedColor = EncodeColor(color);
        if (string.Equals(markerStyle, "Square", StringComparison.OrdinalIgnoreCase))
        {
            builder.Append($"<rect x=\"{FormatSvgNumber(x - 1.6)}\" y=\"{FormatSvgNumber(y - 1.6)}\" width=\"3.2\" height=\"3.2\" fill=\"{encodedColor}\"/>");
        }
        else if (string.Equals(markerStyle, "Diamond", StringComparison.OrdinalIgnoreCase))
        {
            builder.Append($"<polygon points=\"{FormatSvgNumber(x)},{FormatSvgNumber(y - 2)} {FormatSvgNumber(x + 2)},{FormatSvgNumber(y)} {FormatSvgNumber(x)},{FormatSvgNumber(y + 2)} {FormatSvgNumber(x - 2)},{FormatSvgNumber(y)}\" fill=\"{encodedColor}\"/>");
        }
        else
        {
            builder.Append($"<circle cx=\"{FormatSvgNumber(x)}\" cy=\"{FormatSvgNumber(y)}\" r=\"1.8\" fill=\"{encodedColor}\"/>");
        }
    }

    /// <summary>优先使用模板系列颜色；未设置时从稳定调色板取色。</summary>
    private static string GetSeriesColor(ChartLayoutSeries series, int index)
    {
        string[] colors = ["#0969da", "#2da44e", "#bf8700", "#cf222e", "#8250df", "#1b7c83"];
        return string.IsNullOrWhiteSpace(series.Color) ? colors[index % colors.Length] : series.Color;
    }
    private static void AppendPieChart(StringBuilder builder, IReadOnlyList<ChartLayoutPoint> points)
    {
        double total = points.Sum(point => Math.Abs(point.Value));

        if (total <= 0)
        {
            builder.Append("<circle cx=\"50\" cy=\"34\" r=\"16\" fill=\"#d0d7de\"/>");
            return;
        }

        double cumulative = 0;
        string[] colors = ["#0969da", "#2da44e", "#bf8700", "#cf222e", "#8250df", "#1b7c83"];

        for (int index = 0; index < points.Count; index++)
        {
            double startAngle = cumulative / total * 360;
            cumulative += Math.Abs(points[index].Value);
            double endAngle = cumulative / total * 360;
            AppendPieSlice(builder, 50, 34, 17, startAngle, endAngle, colors[index % colors.Length]);
        }
    }

    private static void AppendPieSlice(StringBuilder builder, double centerX, double centerY, double radius, double startAngle, double endAngle, string color)
    {
        (double startX, double startY) = PointOnCircle(centerX, centerY, radius, endAngle);
        (double endX, double endY) = PointOnCircle(centerX, centerY, radius, startAngle);
        int largeArc = endAngle - startAngle > 180 ? 1 : 0;

        builder.Append("<path d=\"M ");
        builder.Append(FormatSvgNumber(centerX));
        builder.Append(' ');
        builder.Append(FormatSvgNumber(centerY));
        builder.Append(" L ");
        builder.Append(FormatSvgNumber(startX));
        builder.Append(' ');
        builder.Append(FormatSvgNumber(startY));
        builder.Append(" A ");
        builder.Append(FormatSvgNumber(radius));
        builder.Append(' ');
        builder.Append(FormatSvgNumber(radius));
        builder.Append(" 0 ");
        builder.Append(largeArc.ToString(CultureInfo.InvariantCulture));
        builder.Append(" 0 ");
        builder.Append(FormatSvgNumber(endX));
        builder.Append(' ');
        builder.Append(FormatSvgNumber(endY));
        builder.Append(" Z\" fill=\"");
        builder.Append(color);
        builder.Append("\"/>");
    }

    private static (double X, double Y) PointOnCircle(double centerX, double centerY, double radius, double angle)
    {
        double radians = (angle - 90) * Math.PI / 180;
        return (centerX + (radius * Math.Cos(radians)), centerY + (radius * Math.Sin(radians)));
    }

    /// <summary>输出子报表的已展开内容，点击明细时沿用外层预览的物理页码。</summary>
    /// <param name="builder">当前 HTML 正文。</param>
    /// <param name="subreport">已准备的子报表布局。</param>
    /// <param name="view">所属物理页码和可选预览配置。</param>
    private static void AppendSubreport(StringBuilder builder, SubreportLayoutContent subreport, (int Page, HtmlPreviewInteraction? Interaction) view)
    {
        if (subreport.ExpandedComponents.Count > 0)
        {
            foreach (LayoutComponent component in subreport.ExpandedComponents)
            {
                AppendComponent(builder, component, view);
            }

            return;
        }

        builder.Append("<div class=\"subreport-message\">");
        builder.Append(Encode($"子报表: {subreport.TemplateReference}"));

        if (!string.IsNullOrWhiteSpace(subreport.DataSourceName))
        {
            builder.Append("<br>");
            builder.Append(Encode($"数据源: {subreport.DataSourceName}"));
        }

        if (!string.IsNullOrWhiteSpace(subreport.DiagnosticMessage))
        {
            builder.Append("<br>");
            builder.Append(Encode(subreport.DiagnosticMessage));
        }

        builder.Append("</div>");
    }

    /// <summary>保留旧实线原生表格；非实线用冻结原生格网及独立共享SVG笔画。</summary>
    /// <param name="builder">当前HTML缓冲区。</param><param name="table">已准备表格。</param><param name="component">表格坐标与基础外观。</param>
    private static void AppendTable(StringBuilder builder, TableLayoutContent table, LayoutComponent component)
    {
        bool vectorBorders = WebMarkup.HtmlTableBorderMarkup.Required(table, component);
        IReadOnlyList<TableBorderStroke>? strokes = vectorBorders ? WebMarkup.HtmlTableBorderMarkup.Create(table, component) : null;
        double height = vectorBorders ? WebMarkup.HtmlTableBorderMarkup.Height(table) : 0;
        if (vectorBorders) builder.AppendLine(FormattableString.Invariant($"<table style=\"table-layout:fixed;border-collapse:separate;border-spacing:0;height:{LayoutUnitConverter.MillimetersToPixels(height):R}px;\">"));
        else builder.AppendLine("<table>");
        IReadOnlyList<double> columnPercentages = table.ResolveColumnWidths(100);
        if (columnPercentages.Count > 0)
        {
            builder.Append("<colgroup>");
            foreach (double width in columnPercentages)
            {
                builder.Append("<col style=\"width:");
                builder.Append(width.ToString("0.####", CultureInfo.InvariantCulture));
                builder.Append("%\">");
            }
            builder.AppendLine("</colgroup>");
        }

        int headerCount = table.RepeatHeader ? Math.Clamp(table.HeaderRowCount, 0, table.Rows.Count) : 0;
        builder.AppendLine(headerCount > 0 ? "<thead>" : "<tbody>");
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            if (rowIndex == headerCount && headerCount > 0) builder.AppendLine("</thead><tbody>");
            TableLayoutRow row = table.Rows[rowIndex];
            builder.Append("<tr style=\"height:");
            builder.Append(ToPixel(row.Height));
            builder.AppendLine("px\">");

            foreach (TableLayoutCell cell in row.Cells)
            {
                builder.Append("<td");
                AppendSpan(builder, "colspan", cell.ColumnSpan);
                AppendSpan(builder, "rowspan", cell.RowSpan);
                AppendTableCellStyle(builder, cell, component, vectorBorders);
                builder.Append('>');
                if (vectorBorders) WebMarkup.HtmlTableBorderMarkup.AppendText(builder, cell);
                else builder.Append(Encode(cell.Text));
                builder.AppendLine("</td>");
            }

            builder.AppendLine("</tr>");
        }

        builder.AppendLine(headerCount == table.Rows.Count && headerCount > 0 ? "</thead>" : "</tbody>");
        builder.AppendLine("</table>");
        if (strokes is not null) WebMarkup.HtmlTableBorderMarkup.Append(builder, component, height, strokes);
    }

    /// <summary>把布局单元格的条件样式写为安全的内联 CSS。</summary>
    /// <param name="builder">HTML缓冲区。</param><param name="cell">格级外观。</param><param name="component">基础外观。</param><param name="vectorBorders">由共享笔画独立绘制边框并固定内容盒。</param>
    private static void AppendTableCellStyle(StringBuilder builder, TableLayoutCell cell, LayoutComponent component, bool vectorBorders)
    {
        builder.Append(" style=\"");
        builder.Append(cell.WordWrap ? "white-space:pre-wrap;" : "white-space:pre;overflow-wrap:normal;");
        if (cell.Padding is { } padding)
        {
            var copy = ReportPaddingGeometry.Copy(padding)!;
            builder.Append(FormattableString.Invariant($"padding:{copy.Top}mm {copy.Right}mm {copy.Bottom}mm {copy.Left}mm;box-sizing:border-box;"));
        }
        if (!string.IsNullOrWhiteSpace(cell.FontFamily)) builder.Append($"font-family:'{WebUtility.HtmlEncode(cell.FontFamily)}';");
        if (!string.IsNullOrWhiteSpace(cell.Foreground)) builder.Append($"color:{EncodeColor(cell.Foreground)};");
        if (!string.IsNullOrWhiteSpace(cell.Background)) builder.Append($"background-color:{EncodeColor(cell.Background)};");
        if (cell.FontSize is > 0) builder.Append($"font-size:{cell.FontSize.Value.ToString(CultureInfo.InvariantCulture)}pt;");
        if (cell.Bold is not null) builder.Append(cell.Bold.Value ? "font-weight:bold;" : "font-weight:normal;");
        if (cell.Italic is not null) builder.Append(cell.Italic.Value ? "font-style:italic;" : "font-style:normal;");
        if (cell.HorizontalAlignment != TextHorizontalAlignment.Left) builder.Append($"text-align:{cell.HorizontalAlignment.ToString().ToLowerInvariant()};");
        if (cell.VerticalAlignment != TextVerticalAlignment.Top) builder.Append($"vertical-align:{cell.VerticalAlignment.ToString().ToLowerInvariant()};");
        // 每个格子都显式消费继承边框，不能依赖全局灰色1px CSS掩盖模板样式。
        if (vectorBorders) builder.Append("position:relative;padding:0;border:none;");
        else AppendTableCellBorders(builder, cell, component);
        builder.Append('\"');
    }
    /// <summary>把单元格独立四边框写为 CSS；显式未选择的边使用 none 覆盖表格默认边框。</summary>
    private static void AppendTableCellBorders(StringBuilder builder, TableLayoutCell cell, LayoutComponent component)
    {
        foreach ((ReportBorderLines Line, string Name) side in new[] { (ReportBorderLines.Left, "left"), (ReportBorderLines.Top, "top"), (ReportBorderLines.Right, "right"), (ReportBorderLines.Bottom, "bottom") })
        {
            var border = TableCellBorderResolver.Resolve(component, cell, side.Line);
            builder.Append(border.Visible ? $"border-{side.Name}:{GetCssBorderWidth(border.Width)}px solid {EncodeColor(border.Color)};" : $"border-{side.Name}:none;");
        }
    }
    /// <summary>HTML边框沿用模型像素语义；非有限或非正宽度统一回退1，禁止输出NaN/Infinity CSS。</summary>
    private static string GetCssBorderWidth(double width) =>
        ReportBorderWidthConverter.NormalizePixels(width).ToString(CultureInfo.InvariantCulture);

    private static void AppendSpan(StringBuilder builder, string name, int value)
    {
        if (value <= 1)
        {
            return;
        }

        builder.Append(' ');
        builder.Append(name);
        builder.Append("=\"");
        builder.Append(value.ToString(CultureInfo.InvariantCulture));
        builder.Append('"');
    }

    private static void AppendSize(StringBuilder builder, double width, double height)
    {
        builder.Append("width:");
        builder.Append(ToPixel(width));
        builder.Append("px;height:");
        builder.Append(ToPixel(height));
        builder.Append("px;");
    }

    private static void AppendBounds(StringBuilder builder, LayoutRectangle bounds)
    {
        builder.Append("left:");
        builder.Append(ToPixel(bounds.Left));
        builder.Append("px;top:");
        builder.Append(ToPixel(bounds.Top));
        builder.Append("px;width:");
        builder.Append(ToPixel(bounds.Width));
        builder.Append("px;height:");
        builder.Append(ToPixel(bounds.Height));
        builder.Append("px;");
    }

    private static string ToPixel(double millimeters)
    {
        return LayoutUnitConverter.MillimetersToPixels(millimeters).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string FormatSvgNumber(double value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string SanitizeBasicHtml(string value)
    {
        // 仅保留不带属性的基础排版标签，避免模板内容注入脚本、事件或外部资源。
        string clean = System.Text.RegularExpressions.Regex.Replace(value, @"<(script|style)[^>]*>[\s\S]*?</\1>", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(clean, @"</?([a-z0-9]+)[^>]*>", match =>
        {
            string name = match.Groups[1].Value.ToLowerInvariant();
            if (name is not ("b" or "strong" or "i" or "em" or "u" or "br" or "p" or "div" or "ul" or "ol" or "li")) return string.Empty;
            bool closing = match.Value.StartsWith("</", StringComparison.Ordinal);
            return name == "br" ? "<br>" : closing ? $"</{name}>" : $"<{name}>";
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    /// <summary>网页颜色边界转换与标记转义，避免误改文字中的十六进制字面量。</summary>
    private static string EncodeColor(string? value) => Encode(WebMarkup.ReportWebColor.ToCss(value));

    private static string Encode(string? value)
    {
        return WebUtility.HtmlEncode(value ?? string.Empty);
    }
}

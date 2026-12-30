using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Imaging;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering.Navigation;

namespace ArtsReport.Rendering;

/// <summary>
/// 提供 HTML 报表渲染能力。
/// </summary>
public sealed partial class HtmlReportRenderer : IReportRenderer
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
        AppendPaperRules(builder, context.LayoutDocument.Pages);
        builder.AppendLine("body{margin:0;background:#f4f5f7;font-family:Arial,'Microsoft YaHei',sans-serif;color:#000;}");
        builder.AppendLine(".report-page{position:relative;margin:24px auto;background:#fff;box-shadow:0 2px 12px rgba(0,0,0,.12);overflow:hidden;}");
        builder.AppendLine(".report-band{position:absolute;}");
        builder.AppendLine("@media print{body{background:white;print-color-adjust:exact}.report-page{margin:0;box-shadow:none;break-after:page}.report-page:last-child{break-after:auto}}");
        builder.AppendLine(".report-component{position:absolute;box-sizing:border-box;overflow:hidden;}");
        // 描边以顶点为中心。外框与 SVG 同时裁切会在边缘恰好落在整数像素时丢掉整条边。
        builder.AppendLine(".report-component.shape-object,.shape-object>svg{overflow:visible}.shape-object>svg{display:block}");
        if (context.Purpose == RenderPurpose.Preview && context.FormatOptions is HtmlPreviewInteraction)
            builder.AppendLine(".report-map{cursor:grab;user-select:none;touch-action:none}.report-map-layer{position:absolute;inset:0;transform-origin:0 0}.report-map .shape-object{pointer-events:none}.report-map .shape-object[data-ar-detail] svg>*{pointer-events:visiblePainted}.report-map[data-panning] *{cursor:grabbing!important}@media print{.report-map-layer{transform:none!important}}");
        builder.AppendLine(".text-object{white-space:pre-wrap;font-size:13px;line-height:1.35;}");
        builder.AppendLine(".picture-object{border:1px solid #d0d7de;background:#f6f8fa;color:#57606a;display:flex;align-items:center;justify-content:center;font-size:12px;}");
        builder.AppendLine(".table-object table{width:100%;height:100%;table-layout:fixed;border-collapse:collapse;font-size:12px;}");
        builder.AppendLine(".table-object td{border:1px solid #d0d7de;padding:1px 2px;vertical-align:top;overflow-wrap:anywhere;overflow:hidden;}");
        if (context.Purpose == RenderPurpose.Preview)
            builder.AppendLine("@media screen{td[data-arts-table-command],[data-arts-matrix-detail]{cursor:pointer}td[data-arts-matrix-detail]:is(:hover,:focus-visible){background:var(--matrix-hover,#ffefc4)!important}.chart-object g[data-arts-matrix-detail]:is(:hover,:focus-visible){filter:brightness(1.15)}}");
        builder.AppendLine(".barcode-object{border:1px solid #d0d7de;background:#fff;color:#1f2328;font-size:10px;text-align:center;}");
        builder.AppendLine(".barcode-object svg,.chart-object svg{width:100%;height:100%;display:block;}");
        builder.AppendLine(".chart-object{border:1px solid #d0d7de;background:#fff;color:#0969da;font-size:11px;}");
        builder.AppendLine(".subreport-message{padding:4px;border:1px dashed #8c959f;background:#fffdf0;color:#57606a;font-size:12px;text-align:center;}");
        builder.AppendLine(".report-watermark{position:absolute;inset:0;display:flex;align-items:center;justify-content:center;pointer-events:none;overflow:hidden;user-select:none;}");
        builder.AppendLine(".report-watermark-text{white-space:nowrap;font-weight:600;transform-origin:center;}");
        builder.AppendLine(".report-hyperlink{color:inherit;text-decoration:none;display:block;width:100%;height:100%;}");
        if (context.Purpose == RenderPurpose.Preview && context.LayoutDocument.Outlines.Count > 0)
            builder.AppendLine(".report-outline{position:fixed;left:6px;top:6px;max-height:85vh;max-width:320px;overflow:auto;z-index:50;background:#fff;border:1px solid #bac6d5;border-radius:4px;padding:6px 10px;font:13px/1.7 system-ui}.report-outline summary{cursor:pointer}.report-outline .report-hyperlink{height:auto;color:#24578a}.report-outline a:hover{text-decoration:underline}.report-outline ul{list-style:none;padding-left:13px;margin:0}@media print{.report-outline{display:none}}");
        builder.AppendLine(".report-input{box-sizing:border-box;width:100%;height:100%;margin:0;padding:0;border:none;resize:none;overflow:hidden;color:inherit;background:transparent;font:inherit}");
        builder.AppendLine(".checkbox-object>input.report-input{appearance:none;position:absolute;inset:0;cursor:pointer;z-index:1;outline-offset:-2px}.checkbox-object>input:checked~[data-state=unchecked],.checkbox-object>input:not(:checked)~[data-state=checked]{display:none!important}@media print{.report-input{outline:none}}");
        builder.AppendLine("@media print{.report-component[data-printable=false]{display:none!important;}}");
        builder.AppendLine("@media print{.report-rfid{display:none!important;}}");
        if (context.Format != RenderFormat.Html || context.Purpose == RenderPurpose.Print)
            builder.AppendLine(".report-rfid{display:none!important;}");
        builder.AppendLine("</style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");

        var interaction = context.Purpose == RenderPurpose.Preview ? context.FormatOptions as HtmlPreviewInteraction : null;
        if (interaction != null && context.LayoutDocument.Outlines.Count > 0)
        {
            builder.Append("<details class=\"report-outline\"><summary>报表大纲</summary><nav aria-label=\"报表大纲\">");
            AppendOutline(builder, context.LayoutDocument.Outlines, 0);
            builder.AppendLine("</nav></details>");
        }
        foreach (ReportLayoutPage page in context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages)
        {
            AppendPage(builder, page, interaction);
        }

        builder.AppendLine("</body>");
        builder.AppendLine("</html>");

        return builder.ToString();
    }

    /// <summary>纸面内已有模板页边距。声明实际纸型并关闭浏览器额外页边距，混合纸型按物理页指定。</summary>
    private static void AppendPaperRules(StringBuilder builder, IReadOnlyList<ReportLayoutPage> pages)
    {
        var sizes = pages.GroupBy(page => (page.Width, page.Height)).ToArray();
        for (int index = 0; index < sizes.Length; index++)
        {
            var size = sizes[index];
            if (!double.IsFinite(size.Key.Width) || !double.IsFinite(size.Key.Height) ||
                size.Key.Width <= 0 || size.Key.Height <= 0) continue;
            string name = sizes.Length > 1 ? " arPaper" + index : "";
            builder.AppendLine(FormattableString.Invariant($"@page{name}{{margin:0;size:{size.Key.Width:0.####}mm {size.Key.Height:0.####}mm}}"));
            if (sizes.Length > 1)
                foreach (var page in size)
                    builder.AppendLine($"#page-{page.PageNumber}{{page:{name}}}");
        }
    }

    /// <summary>将已准备的大纲绑定到物理页和页内纵坐标。导航位于纸张外侧，不参与打印。</summary>
    private static void AppendOutline(StringBuilder builder, IReadOnlyList<LayoutOutlineNode> nodes, int depth)
    {
        if (nodes.Count == 0 || depth >= 64) return;
        builder.Append("<ul>");
        foreach (var node in nodes)
        {
            builder.Append($"<li><a class=\"report-hyperlink\" href=\"#page-{node.PageNumber}\" data-outline-y=\"{ToPixel(node.Top)}\">{Encode(node.Text)}</a>");
            AppendOutline(builder, node.Children, depth + 1);
            builder.Append("</li>");
        }
        builder.Append("</ul>");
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
        if (!string.IsNullOrWhiteSpace(band.Background))
            builder.Append($"background-color:{EncodeColor(band.Background)};");
        AppendTexture(builder, band.TextureFill);
        builder.AppendLine("\">");
        WebMarkup.HtmlTableBorderMarkup.AppendBandBorder(builder, band);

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
            "TableObject" or "MatrixObject" => "table-object",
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
        if (view.Interaction is not null && component.Content is ContainerLayoutContent { IsMap: true })
        {
            cssClass += " report-map";
            builder.Append(" tabindex=\"0\" role=\"region\" aria-label=\"地图\" title=\"拖动平移，滚轮缩放，Home 复位\"");
        }
        if (component.Content is TextLayoutContent && component.SourceName is { Length: > 0 } sourceName &&
            view.Interaction?.TextMessages?.TryGetValue(sourceName, out var prefix) == true)
            builder.Append($" data-arts-text-message=\"{Encode(prefix)}\" role=\"button\" tabindex=\"0\"");
        if (component.Content is CheckBoxLayoutContent { DetailKey: { } key } toggle &&
            view.Interaction?.ToggleDetailCommand?.Invoke(component.SourceName, key) is { Length: > 0 } action)
        {
            string label = toggle.IsChecked ? "展开明细" : "收起明细";
            builder.Append($" data-arts-toggle-detail=\"{Encode(action)}\" role=\"button\" tabindex=\"0\" aria-expanded=\"{(toggle.IsChecked ? "false" : "true")}\" aria-label=\"{label}\" title=\"{label}\"");
        }
        // 仅授权预览分配点击命令，目标路径、参数名和行值不能用作浏览器提交内容。
        if (component.HyperlinkKind is ReportHyperlinkKind.DetailReport or ReportHyperlinkKind.DetailPage &&
            view.Interaction?.DetailCommand?.Invoke(view.Page, component) is { Length: > 0 } command)
            builder.Append($" data-ar-detail=\"{Encode(command)}\" role=\"button\" tabindex=\"0\" title=\"查看明细\"");
        builder.Append($" class=\"report-component {cssClass}\" style=\"");
        // 顶层布局是页面绝对坐标，但HTML嵌在带内；只扣带原点一次。容器/子报表孩子本来就是局部坐标，保持缺省0。
        AppendBounds(builder, component.Bounds with { Left = component.Bounds.Left - parent.Left, Top = component.Bounds.Top - parent.Top });
        if (component.IsMergedDuplicate) builder.Append("z-index:1;");
        AppendConditionalStyle(builder, component);
        if (component.IsTableCellComponent && component.Content is TextLayoutContent { Text.Length: 0 })
            builder.Append("pointer-events:none;");
        if (component.IsTableCellComponent && component.Content is PictureLayoutContent { Tile: true })
            builder.Append("pointer-events:none;border:0;background:transparent;");
        builder.Append("\">");
        string? href = ResolveSafeHyperlinkHref(component);
        if (href is not null)
        {
            string target = component.HyperlinkOpenInNewTab ? " target=\"_blank\" rel=\"noopener noreferrer\"" : string.Empty;
            builder.Append($"<a class=\"report-hyperlink\" href=\"{Encode(href)}\"{target}>");
        }
        if (view.Interaction != null && component.Editable && component.Content is TextLayoutContent entry)
            builder.Append($"<textarea class=\"report-input\" aria-label=\"{Encode(component.SourceName)}\">{Encode(entry.Text)}</textarea>");
        else if (view.Interaction != null && component.Editable && component.Content is CheckBoxLayoutContent mark && mark.DetailKey is null)
        {
            builder.Append($"<input type=\"checkbox\" class=\"report-input\" aria-label=\"{Encode(component.SourceName)}\"{(mark.IsChecked ? " checked" : "")}>");
            // 由原生输入框负责键盘和点击，打印时按当前选中状态显示相同的矢量标记。
            builder.Append(CheckBoxSymbolSvg.Create(mark));
            builder.Append(CheckBoxSymbolSvg.Create(new CheckBoxLayoutContent
            {
                IsChecked = !mark.IsChecked, Text = mark.Text, CheckedSymbol = mark.CheckedSymbol,
                UncheckedSymbol = mark.UncheckedSymbol, CheckColor = mark.CheckColor, CheckWidthRatio = mark.CheckWidthRatio,
            }));
            if (mark.Text.Length > 0) builder.Append(' ').Append(Encode(mark.Text));
        }
        else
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
        else if (component.Content is ChartLayoutContent { Series: [{ DisplayOptions: not null }] })
            builder.Append("background-color:transparent;"); // 原生透明图表不能遮住设计器中位于图表下层的独立标题。
        if (component.GlassBlend is > 0 and <= 1)
            builder.Append(FormattableString.Invariant($"background-image:linear-gradient(rgba(255,255,255,{component.GlassBlend}) 50%,transparent 50%);"));
        AppendTexture(builder, component.TextureFill);
        if (component.TextureFill is not null && component.Content is ShapeLayoutContent shape)
            builder.Append(shape.Kind switch
            {
                ShapeKind.RoundedRectangle => "clip-path:inset(1% round 10%);",
                ShapeKind.Ellipse => "clip-path:ellipse(49% 49%);",
                ShapeKind.Triangle => "clip-path:polygon(50% 1%,99% 99%,1% 99%);",
                ShapeKind.Diamond => "clip-path:polygon(50% 1%,99% 50%,50% 99%,1% 50%);",
                _ => ""
            });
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
                else AppendTextLayer(builder, text, component.Bounds, component.TextTextureFill);
                break;
            case ZipCodeLayoutContent zipCode:
                AppendZipCode(builder, zipCode);
                break;
            case PictureLayoutContent picture:
                AppendPicture(builder, picture);
                break;
            case TableLayoutContent table:
                AppendTable(builder, table, component, view.Interaction);
                break;
            case BarcodeLayoutContent barcode:
                if (barcode.Angle % 360 != 0)
                {
                    bool sideways = barcode.Angle % 180 is 90 or -90;
                    var box = component.Bounds;
                    builder.Append(FormattableString.Invariant($"<div style=\"position:absolute;left:50%;top:50%;width:{(sideways ? box.Height : box.Width):0.####}mm;height:{(sideways ? box.Width : box.Height):0.####}mm;transform:translate(-50%,-50%) rotate({barcode.Angle % 360}deg)\">"));
                }
                if (barcode.EncodedImage is { } imageSource)
                    builder.Append($"<img src=\"{Encode(imageSource)}\" alt=\"{Encode(barcode.Kind + " " + barcode.Value)}\" style=\"display:block;width:100%;height:100%\"/>");
                else AppendBarcode(builder, barcode, component);
                if (barcode.Angle % 360 != 0) builder.Append("</div>");
                break;
            case RfidLayoutContent rfid:
                builder.Append("<span class=\"report-rfid\" style=\"display:flex;align-items:center;justify-content:center;width:100%;height:100%;box-sizing:border-box;border:1px dashed #39748b;color:#16485d;background:#edf8fc\">")
                    .Append(System.Net.WebUtility.HtmlEncode(rfid.PreviewText)).Append("</span>");
                break;
            case ChartLayoutContent chart:
                AppendChart(builder, chart, component, view.Interaction);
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
                var (definition, paint) = shape.FillPattern is { } pattern
                    ? ShapeSvgFill.Create(pattern, shape.FillColor, component.Bounds.Width, component.Bounds.Height, builder.Length)
                    : ("", shape.FillColor ?? "none");
                builder.Append($"<svg width=\"100%\" height=\"100%\" viewBox=\"0 0 100 100\" preserveAspectRatio=\"none\">{definition}<{shapeElement} fill=\"{EncodeColor(paint)}\" stroke=\"{EncodeColor(shape.StrokeColor)}\" stroke-width=\"{ReportUnitConverter.PointsToPixels(Math.Max(.1, shape.StrokeWidth)).ToString(CultureInfo.InvariantCulture)}\" vector-effect=\"non-scaling-stroke\"/></svg>");
                break;
            case LineLayoutContent line:
                // 使用实际像素位移判断方向。零宽或零高的组件仍需要非空 SVG 视口显示笔画及线帽。
                builder.Append("<svg width=\"1\" height=\"1\" style=\"position:absolute;left:0;top:0;overflow:visible\">");
                builder.Append(LineSvgMarkup.Build(line, 0, 0, LayoutUnitConverter.MillimetersToPixels(component.Bounds.Width),
                    LayoutUnitConverter.MillimetersToPixels(component.Bounds.Height)));
                builder.Append("</svg>");
                break;
            case CheckBoxLayoutContent checkBox:
                builder.Append(CheckBoxSymbolSvg.Create(checkBox));
                if (checkBox.Text.Length > 0) builder.Append(' ').Append(Encode(checkBox.Text));
                break;
            case RichTextLayoutContent richText:
                if (richText.IsRtf && richText.ConvertRichText) AppendRtfRuns(builder, richText);
                else if (richText.IsRtf) builder.Append(Encode(RichTextPlainTextConverter.ToPlainText(richText)));
                else builder.Append(richText.IsHtml ? SanitizeBasicHtml(richText.Content) : Encode(richText.Content));
                break;
            case ContainerLayoutContent container:
                bool zoomable = container.IsMap && view.Interaction is not null;
                if (zoomable) builder.Append("<div class=\"report-map-layer\">");
                foreach (LayoutComponent child in container.Components) AppendComponent(builder, child, view);
                if (zoomable) builder.Append("</div>");
                break;
        }
    }

    /// <summary>普通文字使用独立全尺寸视口旋转，两轴对齐作用于整个行块；外层继续固定裁剪、底色和框。</summary>
    private static void AppendTextLayer(StringBuilder builder, TextLayoutContent text, LayoutRectangle bounds, ReportTextureFill? foreground)
    {
        string vertical = text.VerticalAlignment switch { TextVerticalAlignment.Center => "center", TextVerticalAlignment.Bottom => "flex-end", _ => "flex-start" };
        string horizontal = text.HorizontalAlignment switch { TextHorizontalAlignment.Center => "center", TextHorizontalAlignment.Right => "right", TextHorizontalAlignment.Justify => "justify", _ => "left" };
        // 直角旋转先按互换后的长宽折行并对齐，再绕固定框中心旋转，否则窄长标签会按短边折行后被裁掉。
        // 直排标签按字体自然行距放置多行，内层显式行距仍优先，避免继承普通组件的宽松行距后末行越界。
        string viewport = Math.Abs(text.Angle % 180) == 90
            ? FormattableString.Invariant($"left:50%;top:50%;width:{bounds.Height:0.######}mm;height:{bounds.Width:0.######}mm;margin-left:{-bounds.Height / 2:0.######}mm;margin-top:{-bounds.Width / 2:0.######}mm;line-height:normal;")
            : "inset:0;";
        builder.Append($"<div class=\"report-text-viewport\" style=\"position:absolute;{viewport}display:flex;flex-direction:column;justify-content:{vertical};");
        if (foreground is not null)
        {
            AppendTexture(builder, foreground);
            builder.Append("background-clip:text;-webkit-background-clip:text;color:transparent;-webkit-text-fill-color:transparent;");
        }
        if (text.Padding is ReportPadding padding)
            builder.Append(FormattableString.Invariant($"box-sizing:border-box;padding:{padding.Top:0.###}mm {padding.Right:0.###}mm {padding.Bottom:0.###}mm {padding.Left:0.###}mm;"));
        if (text.Angle != 0) builder.Append($"transform:rotate({text.Angle.ToString(CultureInfo.InvariantCulture)}deg);transform-origin:center;");
        // 行块不能被flex压缩，否则多行居中/靠底会错误改变自然高度；裁剪由固定组件承担。
        bool wrap = text.WordWrap && (text.MeasuredLines is null || text.FormattedHtml is not null);
        // 原生文本的 Left/Right 表示阅读方向上的首端/末端。居中和两端对齐只切换段落方向。
        if (text.RightToLeft) horizontal = horizontal switch { "left" => "right", "right" => "left", _ => horizontal };
        string direction = text.RightToLeft ? " dir=\"rtl\"" : string.Empty;
        builder.Append($"\"><div class=\"report-text-lines\"{direction} style=\"width:100%;flex-shrink:0;text-align:{horizontal};white-space:{(wrap ? "pre-wrap" : "pre")};");
        if (text.RightToLeft) builder.Append("direction:rtl;unicode-bidi:isolate;");
        AppendTextLineHeight(builder, text);
        if (text.Underline && !text.IsCellular) builder.Append("text-decoration:underline;text-decoration-skip-ink:none;");
        if (text.Trimming is TextTrimming.EllipsisCharacter or TextTrimming.EllipsisWord) builder.Append("overflow:hidden;text-overflow:ellipsis;");
        else if (text.Trimming is TextTrimming.Character or TextTrimming.Word) builder.Append("overflow:hidden;");
        builder.Append("\">");
        if (text.FormattedHtml is not null)
            builder.Append(SanitizeBasicHtml(text.FormattedHtml));
        else if (text is { HorizontalAlignment: TextHorizontalAlignment.Justify, WordWrap: true, MeasuredLines: { Count: > 1 } measured })
        {
            // 宿主已计算好折行位置。浏览器会把每个换行当成段尾，只有自动折行的行需要强制分散词间距。
            bool[] softBreaks = MeasuredTextLineBreaker.GetSoftLineBreaks(text.Text, measured);
            for (int index = 0; index < measured.Count; index++)
            {
                if (index != 0) builder.Append('\n');
                if (softBreaks[index]) builder.Append("<span style=\"display:inline-block;width:100%;white-space:nowrap;text-align-last:justify;\">");
                builder.Append(Encode(measured[index]));
                if (softBreaks[index]) builder.Append("</span>");
            }
        }
        else builder.Append(Encode(text.MeasuredLines is { } lines ? string.Join("\n", lines) : text.Text));
        builder.Append("</div></div>");
    }

    /// <summary>生成仅含内部位图的 CSS 纹理。镜像单元由固定 SVG 指令和经过校验的图片生成，不拼接外部链接或原始标记。</summary>
    /// <param name="builder">正在写入的带或对象样式。</param>
    /// <param name="texture">空时保留原画刷。</param>
    private static void AppendTexture(StringBuilder builder, ReportTextureFill? texture)
    {
        if (texture is null) return;
        var (source, width, height) = texture.ResolveBitmap();
        bool flipX = texture.WrapMode is TextureWrapMode.TileFlipX or TextureWrapMode.TileFlipXY;
        bool flipY = texture.WrapMode is TextureWrapMode.TileFlipY or TextureWrapMode.TileFlipXY;
        if (flipX || flipY)
        {
            int w = flipX ? 2 * width : width, h = flipY ? 2 * height : height;
            var svg = new StringBuilder($"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}'>");
            svg.Append($"<image id='tile' href='{source}' width='{width}' height='{height}' preserveAspectRatio='none'/>");
            if (flipX) svg.Append($"<use href='#tile' transform='translate({w} 0) scale(-1 1)'/>");
            if (flipY) svg.Append($"<use href='#tile' transform='translate(0 {h}) scale(1 -1)'/>");
            if (flipX && flipY) svg.Append($"<use href='#tile' transform='translate({w} {h}) scale(-1 -1)'/>");
            source = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg.Append("</svg>").ToString()));
            width = w;
            height = h;
        }
        string repeat = texture.WrapMode == TextureWrapMode.Clamp ? "no-repeat" : "repeat";
        builder.Append(FormattableString.Invariant($"background-image:url(&quot;{source}&quot;);background-size:{width}px {height}px;background-repeat:{repeat};background-position:{texture.ImageOffsetX}px {texture.ImageOffsetY}px;print-color-adjust:exact;-webkit-print-color-adjust:exact;"));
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

    /// <summary>按共享逐字符几何输出独立全框，字体沿用组件，边框色和像素线宽显式保留。</summary>
    private static void AppendCellularText(StringBuilder builder, TextLayoutContent content, LayoutComponent component)
    {
        string width = GetCssBorderWidth(component.BorderWidth);
        string color = EncodeColor(component.BorderColor);
        string line = CellularBorderStyle(content.CellBorderStyle);
        bool vector = line is "dotted" or "dashed";
        string border = vector ? "none" : $"{width}px {line} {color}";
        bool shareX = content.Cells.Any(c => c.Bounds.Left > 0 && Math.Abs(c.Bounds.Left - c.Bounds.Width) < .00001);
        bool shareY = content.Cells.Any(c => c.Bounds.Top > 0 && Math.Abs(c.Bounds.Top - c.Bounds.Height) < .00001);
        builder.Append("<div class=\"cellular-grid\" style=\"position:relative;width:100%;height:100%\">");
        foreach (CellularTextLayoutCell cell in content.Cells)
        {
            builder.Append($"<span class=\"cellular-cell\" style=\"position:absolute;box-sizing:border-box;border:{border};display:flex;align-items:center;justify-content:center;");
            if (shareX && cell.Bounds.Left > 0) builder.Append("border-left:0;");
            if (shareY && cell.Bounds.Top > 0) builder.Append("border-top:0;");
            AppendBounds(builder, cell.Bounds);
            builder.Append("\">").Append(Encode(cell.Text)).Append("</span>");
        }
        if (vector) AppendCellularBorderPaths(builder, component, content, shareX, shareY);
        builder.Append("</div>");
    }

    /// <summary>浏览器打印会把细 CSS 点线合并成实线。以矢量路径固定点划节奏，无格距时每条相邻边只画一次。</summary>
    private static void AppendCellularBorderPaths(StringBuilder builder, LayoutComponent component, TextLayoutContent text, bool shareX, bool shareY)
    {
        double width = ReportBorderWidthConverter.NormalizePixels(component.BorderWidth);
        double w = LayoutUnitConverter.MillimetersToPixels(component.Bounds.Width);
        double h = LayoutUnitConverter.MillimetersToPixels(component.Bounds.Height);
        if (w <= 0 || h <= 0) return;
        string dash = string.Join(" ", LineDashPattern.FromStyle(text.CellBorderStyle).Select(v => FormatSvgNumber(v * width)));
        string color = ShapeSvgFill.Color(component.BorderColor, "#000000");
        builder.Append($"<svg class=\"cellular-borders\" aria-hidden=\"true\" style=\"position:absolute;inset:0;width:100%;height:100%;pointer-events:none\" viewBox=\"0 0 {FormatSvgNumber(w)} {FormatSvgNumber(h)}\" preserveAspectRatio=\"none\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{FormatSvgNumber(width)}\" stroke-dasharray=\"{dash}\"><path d=\"");
        foreach (var cell in text.Cells)
        {
            LayoutRectangle b = cell.Bounds;
            string left = Edge(b.Left, w), top = Edge(b.Top, h), right = Edge(b.Right, w), bottom = Edge(b.Bottom, h);
            // 线宽 1 像素时，垂直于边线的坐标落在半像素中心。点线沿线方向要从像素边界
            // 起笔，否则首点在相邻两像素各占一半，所有 1:1 的黑白间隔都会变成灰实线。
            bool snapDots = text.CellBorderStyle == ReportBorderStyle.Dot && Math.Abs(width - 1) < .001;
            string startX = snapDots ? FormatSvgNumber(Math.Round(LayoutUnitConverter.MillimetersToPixels(b.Left))) : left;
            string startY = snapDots ? FormatSvgNumber(Math.Round(LayoutUnitConverter.MillimetersToPixels(b.Top))) : top;
            if (!shareX || b.Left == 0) builder.Append($"M{left} {startY}V{bottom}");
            if (!shareY || b.Top == 0) builder.Append($"M{startX} {top}H{right}");
            builder.Append($"M{right} {startY}V{bottom}M{startX} {bottom}H{right}");
        }
        builder.Append("\"/></svg>");

        string Edge(double mm, double length) => FormatSvgNumber(Math.Clamp(LayoutUnitConverter.MillimetersToPixels(mm),
            Math.Min(width / 2, length / 2), Math.Max(length / 2, length - width / 2)));
    }

    /// <summary>为设计画布和打印页选择字格边线样式，点划线的打印路径走 SVG。</summary>
    /// <param name="style">组件声明的字格线型。</param>
    /// <returns>合法的 CSS 边线类型。</returns>
    internal static string CellularBorderStyle(ReportBorderStyle style) => style switch
    {
        ReportBorderStyle.Dot => "dotted",
        ReportBorderStyle.Dash or ReportBorderStyle.DashDot or ReportBorderStyle.DashDotDot => "dashed",
        ReportBorderStyle.Double => "double",
        _ => "solid",
    };

    /// <summary>把共享 RTF Run 写成仅含确定样式的安全 span，不执行原始 RTF 或任意 CSS。</summary>
    private static void AppendRtfRuns(StringBuilder builder, RichTextLayoutContent content)
    {
        if (content.MeasuredLines is { } lines)
        {
            // 视觉行已经在布局确定；固定其毫米行框，不能再次由浏览器的normal行距/自动折行改变分页高度。
            for (int index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                string height = line.Height.ToString("0.########", CultureInfo.InvariantCulture);
                builder.Append("<span class=\"rtf-measured-line\" style=\"display:block;white-space:pre;overflow:hidden;height:")
                    .Append(height).Append("mm;line-height:").Append(height).Append("mm");
                var alignment = line.Runs.FirstOrDefault()?.ParagraphAlignment;
                if (alignment.HasValue) builder.Append(";tab-size:12.7mm");
                bool continues = index + 1 < lines.Count && lines[index + 1].ParagraphIndex == line.ParagraphIndex;
                builder.Append(alignment switch
                {
                    TextHorizontalAlignment.Center => ";text-align:center",
                    TextHorizontalAlignment.Right => ";text-align:right",
                    TextHorizontalAlignment.Justify when continues => ";text-align:justify;text-align-last:justify",
                    _ => string.Empty
                }).Append("\">");
                AppendRtfRunContent(builder, line.Runs.Select(run => run.ParagraphAlignment is null && run.Text.Contains('\t')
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

    private static void AppendChart(StringBuilder builder, ChartLayoutContent chart, LayoutComponent component, HtmlPreviewInteraction? interaction)
    {
        IReadOnlyList<ChartLayoutSeries> series = GetEffectiveChartSeries(chart);
        if (series.Count != 0 && series[0].StaticStyle is not null)
        {
            AppendStaticChart(builder, chart, series);
            return;
        }
        bool circular = chart.Kind is ChartKind.Pie or ChartKind.Doughnut;
        var detailCommand = circular && component.HyperlinkKind == ReportHyperlinkKind.DetailPage &&
            string.IsNullOrEmpty(component.HyperlinkValue) ? interaction?.ChartDetailCommand : null;
        if (detailCommand is null && BoundSeriesPlot.Create(chart, component.Bounds.Width, component.Bounds.Height) is { } plot)
        {
            AppendBoundPlot(builder, chart, component, plot);
            return;
        }
        bool exploded = chart.Kind == ChartKind.Doughnut && series.Count > 0 && series[0].ExplodeLargestSlice;
        builder.Append(exploded ? "<svg viewBox=\"0 0 120 60\" role=\"" : "<svg viewBox=\"0 0 100 60\" preserveAspectRatio=\"none\" role=\"");
        builder.Append(detailCommand is null ? "img" : "group");
        builder.Append("\" aria-label=\"");
        builder.Append(Encode(chart.Title));
        builder.Append(exploded
            ? "\"><text x=\"60\" y=\"5\" text-anchor=\"middle\" font-family=\"Segoe UI\" font-size=\"2.9\" font-weight=\"bold\" fill=\"#000\">"
            : "\"><rect width=\"100\" height=\"60\" fill=\"#fff\"/><text x=\"4\" y=\"8\" font-size=\"5\" fill=\"#1f2328\">");
        builder.Append(Encode(chart.Title));
        builder.Append("</text>");
        if (series.Count == 0)
        {
            builder.Append("<text x=\"50\" y=\"32\" text-anchor=\"middle\" font-size=\"5\" fill=\"#57606a\">");
            builder.Append(Encode(chart.DiagnosticMessage ?? "无图表数据"));
            builder.Append("</text></svg>");
            return;
        }

        if (exploded) AppendExplodedRing(builder, series[0].Points, component, detailCommand);
        else if (circular)
        {
            AppendPieChart(builder, series[0].Points, component, detailCommand);
            // 中心遮罩保留在所有分类按钮之外，环内空白区域不能触发下钻。
            if (chart.Kind == ChartKind.Doughnut) builder.Append("<circle cx=\"50\" cy=\"34\" r=\"9\" fill=\"#fff\"/>");
        }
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
    /// <summary>环图和饼图共用已分组的扇区及其分类值，明细命令只由当前预览会话签发。</summary>
    private static void AppendPieChart(StringBuilder builder, IReadOnlyList<ChartLayoutPoint> points,
        LayoutComponent component, Func<LayoutComponent, string, string?>? detailCommand)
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
            var point = points[index];
            if (endAngle <= startAngle) continue;
            string? token = detailCommand?.Invoke(component, point.Category);
            string label = Encode($"{point.Category} {point.Value:N2}");
            if (!string.IsNullOrEmpty(token))
                builder.Append($"<g data-arts-matrix-detail=\"{Encode(token)}\" role=\"button\" tabindex=\"0\" aria-label=\"{label}\"><title>{label}</title>");
            // 起点与终点完全重合时 SVG 圆弧为空，筛选后仅剩一个分类也应当可见且可点击。
            if (endAngle - startAngle >= 360)
                builder.Append($"<circle cx=\"50\" cy=\"34\" r=\"17\" fill=\"{colors[index % colors.Length]}\"/>");
            else AppendPieSlice(builder, 50, 34, 17, startAngle, endAngle, colors[index % colors.Length]);
            if (!string.IsNullOrEmpty(token)) builder.Append("</g>");
        }
    }

    /// <summary>使用独立的内外圆弧分离最大环片，标注与点击位置随扇区一起移动。</summary>
    private static void AppendExplodedRing(StringBuilder builder, IReadOnlyList<ChartLayoutPoint> points,
        LayoutComponent component, Func<LayoutComponent, string, string?>? detailCommand)
    {
        double total = points.Sum(p => Math.Abs(p.Value));
        if (points.Count(p => p.Value != 0) < 2)
        {
            builder.Append("<g transform=\"translate(10 0)\">");
            AppendPieChart(builder, points, component, detailCommand);
            builder.Append("<circle cx=\"50\" cy=\"34\" r=\"9\" fill=\"#fff\"/></g>");
            return;
        }
        string[] colors = ["#438ee8", "#ffb43d", "#e43c00", "#076793", "#659433", "#9748ad"];
        int largest = Enumerable.Range(0, points.Count).MaxBy(i => Math.Abs(points[i].Value));
        double angle = 90;
        static string Position((double X, double Y) p) => FormatSvgNumber(p.X) + " " + FormatSvgNumber(p.Y);
        // 按分类键排列环片，独立于业务记录的输入顺序。
        int paletteIndex = 0;
        foreach (int index in Enumerable.Range(0, points.Count).OrderBy(i => points[i].Category, StringComparer.Ordinal))
        {
            var point = points[index];
            if (point.Value == 0) continue;
            double end = angle + Math.Abs(point.Value) / total * 360;
            double mid = (angle + end) / 2;
            var (x, y) = PointOnCircle(60, 33, index == largest ? 3.5 : 0, mid);
            string At(double radius, double a) => Position(PointOnCircle(x, y, radius, a));
            int large = end - angle > 180 ? 1 : 0;
            string label = Encode($"{point.Category} {point.Value:N2}");
            string? token = detailCommand?.Invoke(component, point.Category);
            if (!string.IsNullOrEmpty(token))
                builder.Append($"<g data-arts-matrix-detail=\"{Encode(token)}\" role=\"button\" tabindex=\"0\" aria-label=\"{label}\"><title>{label}</title>");
            string color = colors[paletteIndex++ % colors.Length];
            builder.Append($"<path d=\"M {At(19, angle)} A 19 19 0 {large} 1 {At(19, end)} L {At(7.6, end)} A 7.6 7.6 0 {large} 0 {At(7.6, angle)} Z\" fill=\"{color}\"/>");
            var tip = PointOnCircle(x, y, 23, mid);
            int direction = tip.X < x ? -1 : 1;
            string anchor = direction < 0 ? "end" : "start";
            builder.Append($"<polyline points=\"{At(19, mid)} {Position(tip)} {Position((tip.X + 4 * direction, tip.Y))}\" stroke=\"silver\" stroke-width=\".15\" fill=\"none\"/>");
            builder.Append($"<text x=\"{FormatSvgNumber(tip.X + 4.5 * direction)}\" y=\"{FormatSvgNumber(tip.Y + .7)}\" text-anchor=\"{anchor}\" font-family=\"Segoe UI\" font-size=\"2.2\" fill=\"#000\">{Encode(point.Category)}: {Encode(point.Value.ToString("G", CultureInfo.CurrentCulture))}</text>");
            if (!string.IsNullOrEmpty(token)) builder.Append("</g>");
            angle = end;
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
    /// <param name="interaction">当前预览会话提供的表格交互，普通文件输出时为空。</param>
    private static void AppendTable(StringBuilder builder, TableLayoutContent table, LayoutComponent component, HtmlPreviewInteraction? interaction)
    {
        bool vectorBorders = WebMarkup.HtmlTableBorderMarkup.Required(table, component);
        bool matrix = component.ComponentKind == nameof(MatrixObject);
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
                if (interaction is not null && cell.PreviewTableCommand is { Length: > 0 } tableCommand)
                    builder.Append($" data-arts-table-command=\"{Encode(tableCommand)}\" role=\"button\" tabindex=\"0\"");
                else if (cell.MatrixDetailPayload is { Length: > 0 } payload && interaction?.MatrixDetailCommand?.Invoke(payload) is { Length: > 0 } detail)
                    builder.Append($" data-arts-matrix-detail=\"{Encode(detail)}\" role=\"button\" tabindex=\"0\" title=\"查看明细\"");
                AppendSpan(builder, "colspan", cell.ColumnSpan);
                AppendSpan(builder, "rowspan", cell.RowSpan);
                AppendTableCellStyle(builder, cell, component, vectorBorders);
                builder.Append('>');
                if (vectorBorders || matrix) WebMarkup.HtmlTableBorderMarkup.AppendText(builder, cell, matrix);
                else builder.Append(Encode(WebMarkup.HtmlTableBorderMarkup.GetDisplayText(cell)));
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
        builder.Append(cell.WordWrap && cell.MeasuredLines is null ? "white-space:pre-wrap;" : "white-space:pre;overflow-wrap:normal;");
        if (cell.MeasuredLines is not null)
            builder.Append(FormattableString.Invariant($"line-height:{cell.MeasuredLineHeight:0.###}mm;"));
        if (cell.MatrixHoverBackground is { } hover)
        {
            if (MatrixGlassFill.TryRead(hover, out var color, out var blend))
                builder.Append("--matrix-hover:").Append(MatrixGlassFill.Create(color, blend)).Append(';');
            else if (hover.Length == 7 && hover[0] == '#' && hover.Skip(1).All(Uri.IsHexDigit))
                builder.Append("--matrix-hover:").Append(hover).Append(';');
        }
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
        if (cell.VerticalAlignment != TextVerticalAlignment.Top)
            builder.Append(cell.VerticalAlignment == TextVerticalAlignment.Center ? "vertical-align:middle;" : "vertical-align:bottom;");
        // 每个格子都显式消费继承边框，不能依赖全局灰色1px CSS掩盖模板样式。
        if (vectorBorders) builder.Append("position:relative;padding:0;border:none;");
        else
        {
            // 浏览器按内容计算的表格行高只是最小值。矩阵已经在布局阶段分页，
            // 必须让格内文字脱离行高计算，避免英文姓名换行后将后续行和合计挤出可打印区域。
            if (component.ComponentKind == nameof(MatrixObject)) builder.Append("position:relative;padding:0;");
            AppendTableCellBorders(builder, cell, component);
        }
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
        // 重新构造白名单标记，未匹配的片段一律按正文编码，原有属性不能直接进入输出。
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        string clean = Regex.Replace(value, @"<(script|style)[^>]*>[\s\S]*?</\1>", string.Empty, options);
        StringBuilder output = new();
        int start = 0;
        foreach (Match match in Regex.Matches(clean, @"<(/?)([a-z0-9]+)\b[^<>]*>", options))
        {
            output.Append(Encode(WebUtility.HtmlDecode(clean[start..match.Index])));
            start = match.Index + match.Length;
            string name = match.Groups[2].Value.ToLowerInvariant();
            bool closing = match.Groups[1].Length != 0;
            if (name == "font")
            {
                // 只允许单个颜色名或六位、三位十六进制色值，忽略字体、地址与事件。
                Match color = Regex.Match(match.Value, """^<font\s+color\s*=\s*["']?([a-z]{1,24}|#[0-9a-f]{3}(?:[0-9a-f]{3})?)["']?\s*>$""", options);
                output.Append(closing ? "</span>" : color.Success ? $"<span style=\"color:{color.Groups[1].Value}\">" : "<span>");
            }
            else if (name is "b" or "strong" or "i" or "em" or "u" or "br" or "p" or "div" or "ul" or "ol" or "li")
                output.Append(name == "br" ? "<br>" : closing ? $"</{name}>" : $"<{name}>");
        }
        return output.Append(Encode(WebUtility.HtmlDecode(clean[start..]))).ToString();
    }
    /// <summary>网页颜色边界转换与标记转义，避免误改文字中的十六进制字面量。</summary>
    private static string EncodeColor(string? value) => Encode(WebMarkup.ReportWebColor.ToCss(value));

    private static string Encode(string? value)
    {
        return WebUtility.HtmlEncode(value ?? string.Empty);
    }
}

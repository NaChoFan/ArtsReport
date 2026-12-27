using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Viewer.Web.Interactive;
using ArtsReport.Viewer.Web.Navigation;

namespace ArtsReport.Viewer.Web;

/// <summary>把已渲染的报表装入独立的 HTML 查看器，样式、工具栏与交互脚本随程序集交付。</summary>
internal static class InteractiveWebViewerShell
{
    private static readonly string Styles = ReadAsset("viewer.css");
    private static readonly string Script = ReadAsset("viewer.js");
    private static readonly XElement Toolbar = XElement.Parse(ReadAsset("toolbar.html"));

    /// <summary>复用 HTML 渲染器的样式与正文，按本次预览选项附加交互区域。</summary>
    /// <param name="baseHtml">渲染器生成的完整 HTML 文档或报表正文。</param>
    /// <param name="document">本次报表定义、准备布局和宿主预览选项。</param>
    /// <param name="navigation">明细命令配置，普通预览时为空。</param>
    /// <returns>可独立打开的 HTML 文档。</returns>
    internal static string Wrap(string baseHtml, WebViewerDocument document, WebViewerNavigation? navigation)
    {
        var (report, layout, options) = document;
        bool hasOutlines = options.ShowOutlinePanel && layout.Outlines.Count > 0;
        StringBuilder sb = new();
        sb.AppendLine("<!doctype html>");
        sb.AppendLine("<html lang=\"zh-CN\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.AppendLine($"<title>{WebUtility.HtmlEncode(report.Name)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(ExtractStyleInnerHtml(baseHtml));
        sb.AppendLine(Styles);
        if (document.Continuation is not null)
        {
            // 首页按绝对毫米定位，禁止浏览器在纸顶再加一次默认页边距。
            sb.AppendLine("@page{margin:0}");
        }
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"ar-shell\" data-ar-viewer=\"interactive\">");
        sb.AppendLine(RenderToolbar(document, hasOutlines, navigation));
        sb.AppendLine("<div class=\"ar-workspace\">");
        if (hasOutlines)
        {
            sb.AppendLine("<aside class=\"ar-outline\" id=\"ar-outline\" aria-label=\"报表大纲\">");
            sb.AppendLine("<strong>大纲目录</strong>");
            AppendOutlineList(sb, layout.Outlines);
            sb.AppendLine("</aside>");
        }

        sb.AppendLine("<main class=\"ar-viewport\" id=\"ar-viewport\" tabindex=\"0\" aria-label=\"报表页面\">");
        sb.AppendLine("<div class=\"ar-pages-stage\" id=\"ar-stage\">");
        sb.AppendLine(ExtractBodyInnerHtml(baseHtml));
        sb.AppendLine("</div>");
        sb.AppendLine("</main>");
        sb.AppendLine("</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("<script>");
        sb.AppendLine(Script);
        sb.AppendLine("</script>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    /// <summary>只修改模板副本，避免并发生成时工具栏开关、页数或导出地址串入其他文档。</summary>
    /// <param name="document">当前报表布局与宿主允许的工具栏功能。</param>
    /// <param name="hasOutlines">本次预览是否含可显示的大纲。</param>
    /// <param name="navigation">当前会话导航，未启用时不生成提交入口。</param>
    /// <returns>已移除不可用控件的工具栏标记。</returns>
    private static string RenderToolbar(WebViewerDocument document, bool hasOutlines, WebViewerNavigation? navigation)
    {
        var (report, layout, options) = document;
        int pageCount = Math.Max(1, layout.Pages.Count);
        XElement toolbar = new(Toolbar);
        var elements = toolbar.Descendants().Where(element => element.Attribute("id") != null)
            .ToDictionary(element => element.Attribute("id")!.Value, StringComparer.Ordinal);
        elements["ar-page-input"].SetAttributeValue("max", pageCount);
        elements["ar-page-total"].Value = pageCount.ToString(CultureInfo.InvariantCulture);
        if (!hasOutlines) elements["ar-toggle-outline"].Remove();
        if (!options.ShowZoom) elements["ar-zoom-group"].Remove();
        if (!options.ShowSearch) elements["ar-search-group"].Remove();
        if (!options.ShowPrintButton) elements["ar-print"].Remove();
        if (!options.EnableGroupFolding) elements["ar-fold-template"].Remove();
        if (navigation is null) elements["ar-navigation"].Remove();
        else
        {
            elements["ar-navigation"].SetAttributeValue("data-start-page", navigation.StartPage);
            if (navigation.BackCommand is null) elements["ar-back"].Remove();
            else elements["ar-back"].SetAttributeValue("data-ar-detail", navigation.BackCommand);
        }
        WebParameterForm.Bind(elements["ar-parameters"], report, options);
        WebContinuationForm.Bind(elements["ar-continuation"], elements["ar-restore"], document, navigation is not null);

        XElement exports = elements["ar-export-select"];
        bool hasExports = false;
        foreach (var pair in options.ExportEndpoints)
        {
            // 整单下载地址可能指向另一份布局，断打时仅允许宿主对当前结果重新签发地址。
            string? url = document.Continuation is null ? pair.Value : options.CreateContinuationExportUrl?.Invoke(pair.Key, layout);
            if (string.IsNullOrWhiteSpace(url)) continue;
            exports.Add(new XElement("option", new XAttribute("value", url), pair.Key));
            hasExports = true;
        }
        if (!hasExports) exports.Remove();
        return toolbar.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>写出可折叠的目录树。物理页与毫米纵坐标用于同名书签消歧和无书签章节定位。</summary>
    /// <param name="sb">当前查看器的 HTML 缓冲区。</param>
    /// <param name="nodes">按报表顺序排列的同级大纲节点。</param>
    private static void AppendOutlineList(StringBuilder sb, IReadOnlyList<LayoutOutlineNode> nodes)
    {
        sb.AppendLine("<ul>");
        foreach (LayoutOutlineNode node in nodes)
        {
            int page = Math.Max(1, node.PageNumber);
            double top = double.IsFinite(node.Top) ? Math.Max(0, node.Top) : 0;
            string href = !string.IsNullOrWhiteSpace(node.Bookmark)
                ? $"#bookmark-{WebUtility.HtmlEncode(node.Bookmark)}"
                : $"#page-{page}";
            bool hasChildren = node.Children.Count > 0;
            sb.Append(hasChildren ? "<li><details open><summary>" : "<li>");
            sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{href}\" data-ar-page=\"{page}\" data-ar-top=\"{top:R}\">");
            sb.Append(WebUtility.HtmlEncode(node.Text)).Append("</a>");
            if (hasChildren)
            {
                sb.Append("</summary>");
                AppendOutlineList(sb, node.Children);
                sb.Append("</details>");
            }
            sb.AppendLine("</li>");
        }
        sb.AppendLine("</ul>");
    }

    /// <summary>读取随查看器内嵌的固定模板、脚本或样式，不访问宿主文件系统。</summary>
    /// <param name="name">程序集内预定义的文件名。</param>
    /// <returns>UTF-8 编码的资源正文。</returns>
    /// <exception cref="InvalidOperationException">程序集打包时遗漏了指定资源。</exception>
    private static string ReadAsset(string name)
    {
        using Stream stream = typeof(InteractiveWebViewerShell).Assembly.GetManifestResourceStream("Interactive/" + name)
            ?? throw new InvalidOperationException($"查看器缺少内嵌资源 {name}。");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>提取正文，兼容自定义渲染器直接返回报表片段的情况。</summary>
    /// <param name="html">宿主传入的 HTML 渲染结果。</param>
    /// <returns>页面正文或原始片段。</returns>
    private static string ExtractBodyInnerHtml(string html)
    {
        int start = html.IndexOf("<body>", StringComparison.OrdinalIgnoreCase);
        int end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return start >= 0 && end > start ? html[(start + 6)..end] : html;
    }

    /// <summary>复用渲染器为报表页提供的基础样式。</summary>
    /// <param name="html">报表渲染结果。</param>
    /// <returns>内联样式正文，未包含样式时返回空字符串。</returns>
    private static string ExtractStyleInnerHtml(string html)
    {
        int start = html.IndexOf("<style>", StringComparison.OrdinalIgnoreCase);
        int end = html.IndexOf("</style>", StringComparison.OrdinalIgnoreCase);
        return start >= 0 && end > start ? html[(start + 7)..end] : string.Empty;
    }
}

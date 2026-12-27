using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Mcp;

/// <summary>复用产品布局/HTML渲染器生成设计预览，不安装表达式求值器、脚本宿主或数据提供程序。</summary>
internal static class TemplateDesignPreview
{
    internal static async Task<object> RenderAsync(ReportDocument report)
    {
        CheckImages(report);
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new() { PageLimit = 3 });
        RenderResult result = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout, Title = report.Name, Purpose = Layout.Output.RenderPurpose.Preview });
        const string policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'\">";
        string html = Encoding.UTF8.GetString(result.Content).Replace("<head>", "<head>" + policy, StringComparison.Ordinal);
        if (Encoding.UTF8.GetByteCount(html) > 4 * 1024 * 1024) throw new ArgumentException("设计预览超过4MiB，请减少模板内容。");
        return new
        {
            contentType = result.ContentType, html, pageCount = layout.Pages.Count,
            pages = layout.Pages.Select(page => new { width = page.Width, height = page.Height }).ToArray(),
            mode = "design", pageLimit = 3,
            notice = "设计预览最多3页；表达式按原文显示，不执行脚本、数据查询或条件求值。不等同于业务数据运行预览。",
        };
    }

    private static void CheckImages(ReportDocument report)
    {
        foreach (ReportComponent component in report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)) CheckComponent(component);
    }

    private static void CheckComponent(ReportComponent component)
    {
        if (component is PictureObject picture)
        {
            // 图片色键处理器支持本地路径；设计工具不能通过模板正文扩大授权目录访问范围。
            foreach (string source in new[] { picture.Source, picture.ImageSourceExpression })
                if (!string.IsNullOrWhiteSpace(source) && !source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("设计预览图片须使用内嵌data:image内容；外部来源请在产品宿主正常预览。");
        }
        if (component is ContainerObject container)
            foreach (ReportComponent child in container.Components) CheckComponent(child);
        if (component is SubreportObject { InlineReport: { } inline }) CheckImages(inline);
    }
}

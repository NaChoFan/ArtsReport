using System.IO;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：长明细自动跨页、每页重复表头、复用命名样式（<see cref="ReportStyle"/>）及页尾书签回跳链接。
/// 适用场景：几十至上百行明细的长单据，阅读时每页都能看到列标题，并可从页尾一键跳回首页标题。
/// </summary>
public static class RepeatedHeaders
{
    /// <summary>
    /// 生成指定行数的长订单跨页 HTML，并在每页页脚添加“第 X / Y 页 · 回到标题”的书签跳转链接。
    /// </summary>
    /// <param name="rowCount">生成的明细行数（范围 10～200，默认 48 行，约占 2～3 页）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含跨页重复表头与书签回跳链接的 HTML 字节数组。</returns>
    public static async Task<byte[]> PaginateLongOrderAsync(
        int rowCount = 48,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售单模板（模板自带 PageHeader，引擎会自动在每一页顶部重复绘制列标题）。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.SetParameter("Caption", $"跨页长订单（共 {rowCount} 条）");

        var rows = Enumerable.Range(1, rowCount).Select(index => new
        {
            Name = $"订单明细 {index:D3}",
            Quantity = 1,
            Price = (decimal)index,
            Amount = (decimal)index
        });
        report.RegisterData(rows, "Items");

        // 第 2 步：启用双遍排版（以获取准确总页数），并注册可复用的命名样式 Navigation。
        report.Document.DoublePass = true;
        report.Document.Styles.Add(new ReportStyle
        {
            Name = "Navigation",
            Foreground = "#14667A",
            Bold = true,
            FontSize = 11
        });

        // 第 3 步：给首页标题设置书签锚点 "start"，在页脚放置指向该书签的跳转链接。
        var titleObject = (TextObject)report.FindObject("Caption")!;
        titleObject.Bookmark = "start";
        titleObject.StyleName = "Navigation";

        var backToTopLink = new TextObject
        {
            Name = "BackToStartLink",
            Text = "第 [Page] / [TotalPages] 页 · 回到标题",
            Width = 175,
            Height = 9,
            StyleName = "Navigation",
            Hyperlink = new ReportHyperlink
            {
                Kind = ReportHyperlinkKind.Bookmark,
                Value = "start"
            }
        };

        report.Document.Pages.Single().Bands.Add(new ReportBand
        {
            Name = "NavigationFooter",
            Kind = ReportBandKind.PageFooter,
            Height = 12,
            Components = [backToTopLink]
        });

        // 第 4 步：渲染输出多页 HTML。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

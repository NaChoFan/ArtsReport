using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：配置双遍总页数（<c>DoublePass</c>）、页面文字水印、镜像装订页边距及 PDF 原生书签目录树。
/// 适用场景：正式装订册、多门店月报等需要“第 X 页 / 共 Y 页”、防伪水印与 PDF 侧边目录导航的文档。
/// </summary>
public static class PageNavigation
{
    /// <summary>
    /// 生成上海、杭州两页门店月报并导出为带原生 PDF 目录书签与水印的文件。
    /// </summary>
    /// <param name="watermarkText">页面水印文字（例如 <c>SAMPLE</c> 或 <c>内部资料</c>）。</param>
    /// <param name="enableWatermark">是否开启页面水印显示。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含 PDF 书签大纲树与总页数页脚的 PDF 字节数组。</returns>
    public static async Task<byte[]> AddBookmarksAndWatermarkAsync(
        string watermarkText = "SAMPLE",
        bool enableWatermark = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白文档并启用 DoublePass（第一遍统计总页数，第二遍填充 [TotalPages]）。
        using Report report = new();
        report.Clear();
        report.Document.DoublePass = true;

        // 第 2 步：为每个门店创建一个独立页面，配置水印、双面装订镜像边距与书签大纲。
        foreach (string store in new[] { "上海", "杭州" })
        {
            var page = new ReportPage
            {
                Name = store,
                Watermark = new ReportWatermark
                {
                    Enabled = enableWatermark,
                    Text = watermarkText
                },
                Settings = new PageSettings
                {
                    MirrorMargins = true,
                    LeftMargin = 20,
                    RightMargin = 10
                }
            };

            var storeTitle = new TextObject
            {
                Name = $"StoreTitle_{store}",
                Text = $"{store}门店月度报告",
                Width = 160,
                Height = 15,
                FontSize = 18,
                Bookmark = store,
                OutlineExpression = $"{store}门店"
            };

            page.Bands.Add(new ReportBand
            {
                Name = $"TitleBand_{store}",
                Kind = ReportBandKind.ReportTitle,
                Height = 20,
                Components = [storeTitle]
            });

            page.Bands.Add(new ReportBand
            {
                Name = $"FooterBand_{store}",
                Kind = ReportBandKind.PageFooter,
                Height = 12,
                Components =
                [
                    new TextObject
                    {
                        Name = $"PageNumber_{store}",
                        Text = "第 [Page] 页 / 共 [TotalPages] 页",
                        Width = 150,
                        Height = 10
                    }
                ]
            });

            report.Document.Pages.Add(page);
        }

        // 第 3 步：导出 PDF；在 PDF 阅读器左侧书签面板可直接按门店跳转。
        RenderResult result = await report.RenderAsync(RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

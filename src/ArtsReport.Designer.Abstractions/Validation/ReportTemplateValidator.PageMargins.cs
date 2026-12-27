using ArtsReport.Core;

namespace ArtsReport.Designer.Abstractions;

public sealed partial class ReportTemplateValidator
{
    /// <summary>旧版布局按页边距平移带内对象，正文左右界和首个页头上界并非纸张的裁切边界。</summary>
    /// <param name="component">直接放置在报表带上的越界候选。</param>
    /// <param name="page">定义物理纸张和装订边距的页面。</param>
    /// <param name="band">使用正文宽度的直接父带。</param>
    /// <param name="contentWidth">已扣除左右边距的正文宽度，单位为毫米。</param>
    /// <returns>矩形与带内正文相交、仅伸入可用页边距且不跨入相邻带时返回真。</returns>
    private static bool FitsLegacyPageMargins(ReportComponent component, ReportPage page, ReportBand band, double contentWidth)
    {
        // 分栏会再次平移对象。直线的有向端点与零宽高不使用正面积矩形的判定。
        if (band.ColumnCount != 1 || component is LineObject || component.Width <= 0 || component.Height <= 0) return false;
        double right = component.Left + component.Width;
        double bottom = component.Top + component.Height;
        if (!double.IsFinite(right) || !double.IsFinite(bottom) || !double.IsFinite(contentWidth) || !double.IsFinite(band.Height)) return false;
        if (contentWidth <= 0 || band.Height <= 0 || right <= 0 || component.Left >= contentWidth
            || bottom <= 0 || component.Top >= band.Height || bottom > band.Height + 0.01) return false;

        PageSettings paper = page.Settings;
        if (!double.IsFinite(paper.Height) || !double.IsFinite(paper.TopMargin)
            || paper.LeftMargin < 0 || paper.RightMargin < 0 || paper.TopMargin < 0) return false;
        // 镜像装订时两种页面均须放得下。只为毫米换算的浮点尾差留量，不能把带边界容差当作纸外空间。
        const double epsilon = 1e-8;
        double smaller = Math.Min(paper.LeftMargin, paper.RightMargin);
        double leftMargin = paper.MirrorMargins ? smaller : paper.LeftMargin;
        double rightMargin = paper.MirrorMargins ? smaller : paper.RightMargin;
        if (component.Left < -leftMargin - epsilon || right > contentWidth + rightMargin + epsilon
            || component.Top < -paper.TopMargin - epsilon || bottom > paper.Height - paper.TopMargin + epsilon) return false;
        if (component.Top >= 0) return true;

        // 打印时首页可先排标题，否则页眉先于栏头。明细行或后续页头的负 Top 会压到前带。
        var first = page.TitleBeforeHeader ? page.Bands.Find(item => item.Visible && item.Kind == ReportBandKind.ReportTitle) : null;
        first ??= page.Bands.Find(item => item.Visible && item.Kind == ReportBandKind.PageHeader);
        first ??= page.Bands.Find(item => item.Visible && item.Kind == ReportBandKind.ColumnHeader);
        return ReferenceEquals(first, band);
    }
}

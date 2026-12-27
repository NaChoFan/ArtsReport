using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Viewer.Web.Navigation;

namespace ArtsReport.Viewer.Web.Interactive;

/// <summary>把同页 POST 的断打请求映射到一次布局，表单不传模板、行数据或下载地址。</summary>
internal static class WebContinuationForm
{
    /// <summary>与参数表单、导航命令和宿主防伪字段隔离的表单前缀。</summary>
    private const string Prefix = "ar-continuation.";

    /// <summary>只在宿主授权且具备主表记录时显示断打面板。恢复整单只在当前结果确为断打时出现。</summary>
    /// <param name="panel">工具栏副本中的断打设置。</param>
    /// <param name="restore">独立恢复表单，不受设置中未提交的值影响。</param>
    /// <param name="document">已完成排版的预览及其服务端数据。</param>
    /// <param name="isDrilldown">钻取会话有独立导航栈，不接受普通预览的重排请求。</param>
    internal static void Bind(XElement panel, XElement restore, WebViewerDocument document, bool isDrilldown)
    {
        var current = document.Continuation;
        if (current is null) restore.Remove();
        else restore.Element("strong")!.Value = FormattableString.Invariant(
            $"断打预览 · 已跳过 {current.SkipRows} 条 · 距纸顶 {current.GetStartMillimeters():0.###} 毫米");

        var (page, band) = FindSource(document.Report, document.Options);
        if (isDrilldown || page is null || band is null)
        {
            panel.Remove();
            return;
        }

        var fields = panel.Descendants("input").ToDictionary(input => input.Attribute("name")!.Value);
        fields[Prefix + "skip"].SetAttributeValue("value", current?.SkipRows ?? 0);
        fields[Prefix + "row"].SetAttributeValue("value", current?.StartRow ?? 1);
        fields[Prefix + "height"].SetAttributeValue("value", current?.StartRow is null ? band.Height : current.RowHeightMillimeters);
        fields[Prefix + "top"].SetAttributeValue("value", current?.TopMillimeters ?? page.Settings.TopMargin);
        if (current is { StartRow: null })
            panel.Descendants("option").Single(item => (string?)item.Attribute("value") == "offset").SetAttributeValue("selected", "selected");
    }

    /// <summary>校验功能授权和两种定位模式的完整字段，最后由核心层统一检查数值范围与起印位置。</summary>
    /// <param name="report">仅由宿主提供的原始模板。</param>
    /// <param name="options">宿主当前授权和数据上下文。</param>
    /// <param name="fields">按原始字段逐个枚举的表单内容，忽略宿主自身的字段。</param>
    /// <returns>断打请求。仅显式恢复命令返回空值。</returns>
    /// <exception cref="InvalidOperationException">未授权或没有可重新排版的数据。</exception>
    /// <exception cref="ArgumentException">请求不完整、重复、模式矛盾或起印位置无效。</exception>
    internal static PrintContinuation? Parse(ReportDocument report, WebReportPreviewOptions options,
        IEnumerable<KeyValuePair<string, string>> fields)
    {
        if (FindSource(report, options).Band is null)
            throw new InvalidOperationException("当前预览未开启断打或没有可用的主表记录。");

        var values = fields.Where(pair => pair.Key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key[Prefix.Length..], pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        string? action = values.GetValueOrDefault("action");
        if (action == "restore" && values.Count == 1) return null;
        string? mode = values.GetValueOrDefault("mode");
        bool byRow = mode == "row";
        int row = 0;
        double height = 0;
        if (action != "preview" || mode is not ("row" or "offset") || values.Count != (byRow ? 6 : 4)
            || !int.TryParse(values.GetValueOrDefault("skip"), NumberStyles.None, CultureInfo.InvariantCulture, out int skip)
            || !double.TryParse(values.GetValueOrDefault("top"), NumberStyles.Float, CultureInfo.InvariantCulture, out double top)
            || byRow && (!int.TryParse(values.GetValueOrDefault("row"), NumberStyles.None, CultureInfo.InvariantCulture, out row)
                || !double.TryParse(values.GetValueOrDefault("height"), NumberStyles.Float, CultureInfo.InvariantCulture, out height)))
            throw new ArgumentException("请检查断打设置中的已印条数、起印方式和纸面位置。", nameof(fields));

        var continuation = new PrintContinuation
        {
            SkipRows = skip, TopMillimeters = top, StartRow = byRow ? row : null, RowHeightMillimeters = height,
        };
        continuation.GetStartMillimeters();
        return continuation;
    }

    /// <summary>从可见页面中寻找实际绑定且有记录的主数据带。单纯字典、虚拟行和关联明细不能提供断打入口。</summary>
    /// <param name="report">本次授权模板。</param>
    /// <param name="options">工具栏授权和当前表集合。</param>
    /// <returns>用于提供起始值的首个主带和页面，无权限或没有记录时均为空。</returns>
    private static (ReportPage? Page, ReportBand? Band) FindSource(ReportDocument report, WebReportPreviewOptions options)
    {
        if (!options.EnableInteractiveToolbar || !options.EnableContinuation) return default;
        foreach (var page in report.Pages.Where(page => page.Visible))
        {
            var band = page.Bands.FirstOrDefault(band => band.Visible && band.Kind == ReportBandKind.Data
                && string.IsNullOrWhiteSpace(band.ParentBandName) && !string.IsNullOrWhiteSpace(band.DataSourceName)
                && options.ExecutionContext.TryGetTable(band.DataSourceName, out var table) && table?.Rows.Count > 0);
            if (band is not null) return (page, band);
        }
        return default;
    }
}

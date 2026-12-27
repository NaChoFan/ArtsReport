using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.Services;

/// <summary>只收集模板声明的候选字体族，不求值条件/正文、不访问数据源；按引用防止容器与内联报表环。</summary>
internal sealed class BrowserReportFontFamilies
{
    private readonly HashSet<string> _families = new(StringComparer.OrdinalIgnoreCase) { "Microsoft YaHei", "sans-serif" };
    private readonly HashSet<object> _visited = new(ReferenceEqualityComparer.Instance);
    private readonly CancellationToken _cancellationToken;

    private BrowserReportFontFamilies(CancellationToken cancellationToken) => _cancellationToken = cancellationToken;

    internal static string[] Collect(ReportDocument report, CancellationToken cancellationToken)
    {
        BrowserReportFontFamilies collector = new(cancellationToken);
        collector.VisitReport(report);
        return collector._families.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void Add(string? family)
    {
        if (!string.IsNullOrWhiteSpace(family)) _families.Add(family);
    }

    private void VisitReport(ReportDocument report)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (!_visited.Add(report)) return;
        // 条件样式未求值，因此预备所有声明样式；避免漏掉运行时命中的字体，但可能包含未使用样式。
        foreach (var style in report.Styles.Where(style => style.ApplyFont)) Add(style.FontFamily);
        foreach (var component in report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)) VisitComponent(component);
    }

    private void AddConditions(IEnumerable<ReportConditionalFormat> conditions)
    {
        foreach (var condition in conditions) Add(condition.FontFamily);
    }

    private void VisitCell(TableCell cell)
    {
        _cancellationToken.ThrowIfCancellationRequested(); Add(cell.FontFamily); AddConditions(cell.ConditionalFormats);
    }

    private void VisitMatrixRow(MatrixRowAppearance row)
    {
        foreach (var cell in row.RowHeaders.Concat(row.Subtotals)) VisitCell(cell);
        VisitCell(row.Detail); if (row.Total is { } total) VisitCell(total);
    }

    private void VisitComponent(ReportComponent component)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (!_visited.Add(component)) return;
        Add(component.FontFamily); AddConditions(component.ConditionalFormats);
        switch (component)
        {
            case ContainerObject container:
                foreach (var child in container.Components) VisitComponent(child);
                break;
            case SubreportObject { InlineReport: { } inline }:
                VisitReport(inline);
                break;
            case TableObject table:
                foreach (var cell in table.Rows.SelectMany(row => row.Cells)) VisitCell(cell);
                break;
            case MatrixObject { Appearance: { } appearance }:
                foreach (var row in appearance.Headers.Concat(appearance.Subtotals)) VisitMatrixRow(row);
                VisitMatrixRow(appearance.Detail); if (appearance.Total is { } total) VisitMatrixRow(total);
                break;
            case RichTextObject { IsRtf: true, ConvertRichText: true } rich:
                // 复用唯一RTF解析器，只读静态正文；表达式返回新RTF/动态字体仍由后续测量安全门禁保护。
                foreach (var run in RichTextPlainTextConverter.ParseRtfRuns(rich.Content, rich.PicturesInParagraph)) Add(run.FontFamily);
                break;
        }
    }
}

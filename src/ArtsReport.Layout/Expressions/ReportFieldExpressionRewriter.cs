using System.Diagnostics.CodeAnalysis;
using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按布局可确定的行源遍历字段表达式，供设计器还原 FRX 引用和字典改名使用，不读取记录或执行脚本。</summary>
public sealed class ReportFieldExpressionRewriter
{
    private readonly Func<string, string?, string> _rewrite;

    private ReportFieldExpressionRewriter(Func<string, string?, string> rewrite) => _rewrite = rewrite;

    /// <summary>就地更新设计文档中的表达式。普通文本只处理启用表达式的片段，自定义分隔符保持不变。</summary>
    /// <param name="report">要编辑的工作副本。</param>
    /// <param name="rewrite">接收表达式和可确定的行源，返回替换结果。无唯一行源时第二个参数为空。</param>
    public static void Rewrite(ReportDocument report, Func<string, string?, string> rewrite)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(rewrite);
        new ReportFieldExpressionRewriter(rewrite).RewriteReport(report);
    }

    /// <summary>按字段、汇总和报表带的实际取值范围提供当前行源。</summary>
    private void RewriteReport(ReportDocument report)
    {
        foreach (var source in report.DataSources)
        foreach (var field in source.Fields)
            field.Expression = RewriteExpression(field.Expression, source.Name);

        foreach (var total in report.Totals)
        {
            var evaluators = report.Pages.SelectMany(page => page.Bands).Where(band => band.Kind == ReportBandKind.Data &&
                (string.IsNullOrWhiteSpace(total.EvaluatorBandName) ||
                 string.Equals(band.Name, total.EvaluatorBandName, StringComparison.OrdinalIgnoreCase)));
            string? source = UniqueRowSource(evaluators);
            total.Expression = RewriteExpression(total.Expression, source);
            total.Condition = RewriteExpression(total.Condition, source);
        }

        foreach (var page in report.Pages)
        {
            string? groupSource = UniqueRowSource(ReportBandExpressionReferences.GetGroupingDataBands(page));
            foreach (var band in page.Bands)
            {
                // 页眉、页脚没有自己的迭代行，不能拿带上的提示名或第一张字典表补全。
                string? source = band.Kind switch
                {
                    ReportBandKind.Data => band.DataSourceName,
                    ReportBandKind.Child => ReportBandExpressionReferences.GetChildRowOwner(page, band)?.DataSourceName,
                    ReportBandKind.GroupHeader or ReportBandKind.GroupFooter => groupSource,
                    ReportBandKind.DataHeader or ReportBandKind.DataFooter => UniqueRowSource(page.Bands.Where(parent =>
                        parent.Kind == ReportBandKind.Data && !string.IsNullOrWhiteSpace(band.ParentBandName) &&
                        string.Equals(parent.Name, band.ParentBandName, StringComparison.OrdinalIgnoreCase))),
                    _ => null,
                };
                band.DetailKeyExpression = RewriteExpression(band.DetailKeyExpression, source);
                band.ParentKeyExpression = RewriteExpression(band.ParentKeyExpression, null);
                band.FilterExpression = RewriteExpression(band.FilterExpression, source);
                band.GroupExpression = RewriteExpression(band.GroupExpression, source);
                band.OutlineExpression = RewriteExpression(band.OutlineExpression, source);
                band.SortExpression = RewriteExpression(band.SortExpression, source);
                foreach (var sort in band.Sorts) sort.Expression = RewriteExpression(sort.Expression, source);
                foreach (var component in band.Components) RewriteComponent(component, source);
            }
        }
    }

    /// <summary>归并分组或汇总可能使用的所有行源，不从多个候选中挑选首项。</summary>
    /// <param name="bands">布局可用的候选数据带。</param>
    /// <returns>唯一内部源名，多源或无候选时返回空。</returns>
    private static string? UniqueRowSource(IEnumerable<ReportBand> bands) =>
        bands.Select(band => band.DataSourceName).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray()
            is [var source] ? source : null;

    /// <summary>递归处理普通组件的宿主行引用。图表和交叉表的数据表达式独立使用其声明源。</summary>
    /// <param name="component">设计副本中的组件，包含容器和单元格子对象。</param>
    /// <param name="source">当前宿主带唯一可确定的行源，固定区域允许为空。</param>
    private void RewriteComponent(ReportComponent component, string? source)
    {
        component.VisibleExpression = RewriteExpression(component.VisibleExpression, source);
        component.PrintableExpression = RewriteExpression(component.PrintableExpression, source);
        component.ExportableExpression = RewriteExpression(component.ExportableExpression, source);
        component.OutlineExpression = RewriteExpression(component.OutlineExpression, source);
        if (component.Hyperlink is { } link) link.Expression = RewriteExpression(link.Expression, source);
        foreach (var format in component.ConditionalFormats) format.Condition = RewriteExpression(format.Condition, source);
        switch (component)
        {
            case TextObject { AllowExpressions: true } text:
                text.Expression = RewriteExpression(text.Expression, source);
                text.Text = RewriteInlineText(text.Text, source, text.Brackets);
                break;
            case PictureObject picture:
                if (picture.SourceKind == PictureSourceKind.DataField) picture.Source = RewriteExpression(picture.Source, source);
                picture.ImageSourceExpression = RewriteExpression(picture.ImageSourceExpression, source);
                break;
            case BarcodeObject code: code.Expression = RewriteExpression(code.Expression, source); break;
            case CheckBoxObject check: check.Expression = RewriteExpression(check.Expression, source); break;
            case RichTextObject rich: rich.Expression = RewriteExpression(rich.Expression, source); break;
            case GaugeObject gauge: gauge.Expression = RewriteExpression(gauge.Expression, source); break;
            case RFIDLabel rfid:
                rfid.EpcBank.Expression = RewriteExpression(rfid.EpcBank.Expression, source);
                rfid.UserBank.Expression = RewriteExpression(rfid.UserBank.Expression, source);
                break;
            case ContainerObject container:
                foreach (var child in container.Components) RewriteComponent(child, source);
                break;
            case TableObject table:
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                {
                    if (cell.AllowExpressions)
                    {
                        cell.Expression = RewriteExpression(cell.Expression, source);
                        cell.Text = RewriteInlineText(cell.Text, source, "[,]");
                    }
                    foreach (var format in cell.ConditionalFormats) format.Condition = RewriteExpression(format.Condition, source);
                    foreach (var child in cell.Components) RewriteComponent(child, source);
                }
                break;
            case ChartObject chart:
                RewriteChart(chart);
                break;
            case MatrixObject matrix:
                matrix.FilterExpression = RewriteExpression(matrix.FilterExpression, matrix.DataSourceName);
                matrix.RowExpression = RewriteExpression(matrix.RowExpression, matrix.DataSourceName);
                matrix.ColumnExpression = RewriteExpression(matrix.ColumnExpression, matrix.DataSourceName);
                if (matrix.Advanced is { } advanced)
                    advanced.SecondaryExpression = RewriteExpression(advanced.SecondaryExpression, matrix.DataSourceName);
                matrix.ValueExpression = RewriteExpression(matrix.ValueExpression, matrix.DataSourceName);
                foreach (var item in matrix.RowDimensions.Concat(matrix.ColumnDimensions))
                    item.Expression = RewriteExpression(item.Expression, matrix.DataSourceName);
                foreach (var measure in matrix.RowMeasures)
                    measure.ValueExpression = RewriteExpression(measure.ValueExpression, matrix.DataSourceName);
                break;
        }
    }

    /// <summary>保留每个系列的有效来源。不同源共享同一分类表达式时，不能将分类锁定到图表的默认表。</summary>
    /// <param name="chart">设计副本中含单系列或多系列绑定的图表。</param>
    private void RewriteChart(ChartObject chart)
    {
        string? source = ReportChartExpressionReferences.GetRequestedDataSource(chart);
        bool mixed = false;
        foreach (var series in chart.Series)
        {
            string? own = ReportChartExpressionReferences.GetRequestedDataSource(chart, series);
            if (string.IsNullOrWhiteSpace(series.CategoryExpression) && !string.Equals(source, own, StringComparison.OrdinalIgnoreCase))
                mixed = true;
            series.CategoryExpression = RewriteExpression(series.CategoryExpression, own);
            series.ValueExpression = RewriteExpression(series.ValueExpression, own);
        }
        chart.CategoryExpression = RewriteExpression(chart.CategoryExpression, mixed ? null : source);
        if (chart.FilterExpression is not null)
        {
            bool local = chart.Series.All(series => string.Equals(source,
                ReportChartExpressionReferences.GetRequestedDataSource(chart, series), StringComparison.OrdinalIgnoreCase));
            chart.FilterExpression = RewriteExpression(chart.FilterExpression, local ? source : null);
        }
        chart.ValueExpression = RewriteExpression(chart.ValueExpression, source);
    }

    /// <summary>保留空属性，避免把未设置的表达式改成空字符串。</summary>
    [return: NotNullIfNotNull(nameof(expression))]
    private string? RewriteExpression(string? expression, string? source) =>
        string.IsNullOrWhiteSpace(expression) ? expression : _rewrite(expression, source);

    /// <summary>按实际分隔符拆分混排正文，独立处理完整片段，保留静态文字、引号和未闭合的尾部。</summary>
    private string RewriteInlineText(string text, string? source, string? brackets)
    {
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        var fragments = ReportTextExpressionParser.Find(text, open, close);
        if (fragments.Count == 0) return text;
        StringBuilder result = new(text.Length);
        int start = 0;
        foreach (var fragment in fragments)
        {
            result.Append(text, start, fragment.Index - start);
            string rewritten = _rewrite($"[{fragment.InnerText}]", source);
            result.Append(open);
            if (rewritten.StartsWith('[') && rewritten.EndsWith(']')) result.Append(rewritten, 1, rewritten.Length - 2);
            else result.Append(rewritten);
            result.Append(close);
            start = fragment.Index + fragment.Length;
        }
        return result.Append(text, start, text.Length - start).ToString();
    }
}

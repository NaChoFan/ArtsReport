using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>图表内容按声明源维护；系列继承分类跨源时显式保留各自原语义，不借宿主Band或猜首表。</summary>
    private static void RenameChartFieldReferences(ChartObject chart, string dataSourceName, string oldName, string newName)
    {
        string? originalCategory = chart.CategoryExpression;
        bool chartUsesSource = string.Equals(ReportChartExpressionReferences.GetRequestedDataSource(chart), dataSourceName, StringComparison.OrdinalIgnoreCase);
        if (chartUsesSource)
        {
            chart.CategoryExpression = RenameFieldExpression(originalCategory, oldName, newName);
            chart.ValueExpression = RenameFieldExpression(chart.ValueExpression, oldName, newName);
        }
        foreach (ChartSeriesDefinition series in chart.Series)
        {
            bool seriesUsesSource = string.Equals(ReportChartExpressionReferences.GetRequestedDataSource(chart, series), dataSourceName, StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(series.CategoryExpression))
            {
                string? desiredCategory = seriesUsesSource ? RenameFieldExpression(originalCategory, oldName, newName) : originalCategory;
                // 图表分类只有一份：不能让另一来源随默认分类变动，也不能让目标来源继续读旧字段。
                // 仅在继承后的表达式确实不同才物化覆盖，沿外层改名的同一个撤销事务。
                if (!string.Equals(desiredCategory, chart.CategoryExpression, StringComparison.Ordinal))
                    series.CategoryExpression = desiredCategory;
            }
            else if (seriesUsesSource)
                series.CategoryExpression = RenameFieldExpression(series.CategoryExpression, oldName, newName);
            if (seriesUsesSource)
                series.ValueExpression = RenameFieldExpression(series.ValueExpression, oldName, newName) ?? string.Empty;
        }
    }
}

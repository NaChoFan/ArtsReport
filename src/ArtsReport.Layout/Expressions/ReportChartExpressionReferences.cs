using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>共用图表有效系列、声明源及表达式优先政策，不解析数据表或执行表达式。</summary>
public static class ReportChartExpressionReferences
{
    /// <summary>返回系列有效非空白覆盖或图表声明源；未声明返回空，不猜外层带或运行首表。</summary>
    /// <param name="chart">图表定义。</param>
    /// <param name="series">可选系列定义；空白覆盖沿正式规则继承图表。</param>
    /// <returns>声明的内部源名或空；不是运行时已解析的实际表名。</returns>
    public static string? GetRequestedDataSource(ChartObject chart, ChartSeriesDefinition? series = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        string? source = string.IsNullOrWhiteSpace(series?.DataSourceName) ? chart.DataSourceName : series.DataSourceName;
        return string.IsNullOrWhiteSpace(source) ? null : source;
    }

    /// <summary>列出实际生效系列的分类/值表达式及声明源，维持空分类回退及旧单系列优先级，保留物理系列下标。</summary>
    /// <param name="chart">待分析图表，不修改定义。</param>
    /// <returns>可能参与求值的元数据引用；不承诺实际表存在或有数据点。</returns>
    public static IReadOnlyList<(string? Expression, string? Source, string Property)> Find(ChartObject chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        List<(string? Expression, string? Source, string Property)> result = [];
        var declared = chart.Series.Select((series, index) => (series, index)).Where(item => IsActive(item.series)).ToArray();
        if (declared.Length == 0)
        {
            if (string.IsNullOrWhiteSpace(chart.ValueExpression)) return result;
            result.Add((chart.CategoryExpression, GetRequestedDataSource(chart), "CategoryExpression"));
            result.Add((chart.ValueExpression, GetRequestedDataSource(chart), "ValueExpression"));
            if (!string.IsNullOrWhiteSpace(chart.FilterExpression))
                result.Add((chart.FilterExpression, GetRequestedDataSource(chart), nameof(chart.FilterExpression)));
            return result;
        }
        foreach (var (series, index) in declared)
        {
            string? source = GetRequestedDataSource(chart, series);
            result.Add((string.IsNullOrWhiteSpace(series.CategoryExpression) ? chart.CategoryExpression : series.CategoryExpression, source, $"系列/{index + 1}/CategoryExpression"));
            result.Add((series.ValueExpression, source, $"系列/{index + 1}/ValueExpression"));
        }
        if (!string.IsNullOrWhiteSpace(chart.FilterExpression))
            foreach (var source in declared.Select(item => GetRequestedDataSource(chart, item.series)).Distinct(StringComparer.OrdinalIgnoreCase))
                result.Add((chart.FilterExpression, source, nameof(chart.FilterExpression)));
        return result;
    }

    /// <summary>正式布局使用同一有效系列判定；兼容单系列仍由原值表达式包装，不改对象。</summary>
    internal static IReadOnlyList<ChartSeriesDefinition> GetEffectiveSeries(ChartObject chart)
    {
        var declared = chart.Series.Where(IsActive).ToArray();
        if (declared.Length > 0) return declared;
        return string.IsNullOrWhiteSpace(chart.ValueExpression) ? [] : [new() { Name = chart.Title, ValueExpression = chart.ValueExpression }];
    }

    private static bool IsActive(ChartSeriesDefinition series) => !string.IsNullOrWhiteSpace(series.ValueExpression);
}

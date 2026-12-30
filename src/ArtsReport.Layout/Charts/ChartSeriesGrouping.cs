using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>将原生图表系列的分类汇总和主从行匹配应用到绘制前的数据点，所有输出共用同一组结果。</summary>
internal static class ChartSeriesGrouping
{
    /// <summary>仅读取未绑定的固定分类数据，不以原生样例点替代空的数据库查询结果。</summary>
    internal static List<ChartLayoutSeries> StaticSeries(ChartObject chart)
    {
        List<ChartLayoutSeries> result = [];
        if (!string.IsNullOrWhiteSpace(chart.DataSourceName) || !string.IsNullOrWhiteSpace(chart.CategoryExpression)) return result;
        foreach (var definition in chart.Series)
        {
            if (!string.IsNullOrWhiteSpace(definition.DataSourceName) || !string.IsNullOrWhiteSpace(definition.CategoryExpression) ||
                definition.FrxOptions.GetValueOrDefault("StaticPoints") is not { Length: > 0 and <= 524288 } raw) continue;
            var series = new ChartLayoutSeries { Name = definition.Name, Kind = definition.Kind, Color = definition.Color,
                StaticStyle = new(definition.FrxOptions, StringComparer.OrdinalIgnoreCase) };
            foreach (string pair in raw.Split(';', 4097).Take(4096))
            {
                int delimiter = pair.IndexOf('=');
                if (delimiter < 0) continue;
                string[] fields = pair[(delimiter + 1)..].Split(',', 9);
                if (fields.Length > 8) continue;
                var values = fields.Select(field => double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN).ToArray();
                if (values.Any(v => !double.IsFinite(v))) continue;
                series.Points.Add(new() { Category = Uri.UnescapeDataString(pair[..delimiter]), Value = values[0],
                    AdditionalValues = values.Length > 1 ? values[1..] : null });
            }
            if (series.Points.Count != 0) result.Add(series);
        }
        return result;
    }

    /// <summary>对带内迷你图识别两张表的等值连接，使用当前主行，不能把所有员工的订单合在一起。</summary>
    /// <param name="definition">当前系列及其保留的原生属性。</param>
    /// <param name="owner">外层带的数据源、当前行。</param>
    /// <param name="source">图表使用的行源。</param>
    /// <returns>筛选后的明细。没有这种等值条件时沿用已有图表行源。</returns>
    internal static IEnumerable<ReportDataRow> Rows(ChartSeriesDefinition definition, (string? Table, ReportDataRow? Row) owner, ReportDataTable source)
    {
        if (owner.Table is null || owner.Row is null || !definition.FrxOptions.TryGetValue("Filter", out var expression))
            return source.Rows;
        var fields = expression.Split("==", StringSplitOptions.TrimEntries);
        if (fields.Length != 2) return source.Rows;
        if (fields[1].StartsWith("[" + owner.Table + ".", StringComparison.OrdinalIgnoreCase)) Array.Reverse(fields);
        if (!fields[0].StartsWith("[" + owner.Table + ".", StringComparison.OrdinalIgnoreCase) || !fields[0].EndsWith(']') ||
            !fields[1].StartsWith("[" + source.Name + ".", StringComparison.OrdinalIgnoreCase) || !fields[1].EndsWith(']')) return source.Rows;
        if (!owner.Row.TryGet(fields[0][(owner.Table.Length + 2)..^1], out var key) || key is null or DBNull) return [];
        string field = fields[1][(source.Name.Length + 2)..^1];
        return source.Rows.Where(row => row.TryGet(field, out var value) && value is not null and not DBNull &&
            ReportValueComparer.Instance.Compare(key, value) == 0);
    }

    /// <summary>按分类或年月汇总点，避免把订单编号之和误当作每月订单数量。</summary>
    /// <param name="definition">FRX 声明的分组、排序及聚合函数。</param>
    /// <param name="series">已从明细计算的分类值，原地替换为汇总后的点。</param>
    internal static void Apply(ChartSeriesDefinition definition, ChartLayoutSeries series)
    {
        var settings = definition.FrxOptions;
        series.ExplodeLargestSlice = settings.GetValueOrDefault("PieExplode") == "BiggestValue";
        var display = settings.Where(item => item.Key is "DataLabel" or "Palette" or "PieLabelStyle" or "PieDrawingStyle"
            or "PieLineColor" or "CollectedItemColor" or "FastLine" or "StrokeWidth" or "TimeScale")
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        if (display.Count != 0) series.DisplayOptions = display;
        if (!settings.TryGetValue("GroupBy", out var group) || group is not ("Months" or "XValue")) return;
        bool count = settings.GetValueOrDefault("GroupFunction") == "Count";
        if (!count && settings.GetValueOrDefault("GroupFunction") is not (null or "Sum")) return;
        // 排序分类系列先按横坐标排列明细，再沿各连续分类累加纵坐标，最后应用展示排序。
        // 并列点的累加次序会影响分位中点。未要求排序时保留首次出现顺序和组内原顺序。
        string? sort = settings.GetValueOrDefault("SortBy");
        if (group == "XValue" && sort is "XValue" or "YValue")
            series.Points.Sort(static (a, b) => string.CompareOrdinal(a.Category, b.Category));
        var points = series.Points.GroupBy(point => group == "Months" ? Month(point.Category) : point.Category)
            .Select(items => count ? new ChartLayoutPoint { Category = items.Key, Value = items.Count() } : Sum(items.Key, items));
        if (settings.GetValueOrDefault("Collect") == "TopN"
            && int.TryParse(settings.GetValueOrDefault("CollectValue"), NumberStyles.None, CultureInfo.InvariantCulture, out int limit) && limit > 0)
        {
            // 先按主键分组并合计，再取金额最高的 N 项。剩余分类共用最后一个独立点，不能再次进入排名。
            var ranked = points.OrderByDescending(item => item.Value).ToList();
            series.Points = ranked.Take(limit).ToList();
            if (ranked.Count > limit)
            {
                var other = Sum(settings.GetValueOrDefault("CollectedItemText") ?? "Others", ranked.Skip(limit));
                other.IsCollected = true;
                series.Points.Add(other);
            }
            return;
        }
        series.Points = sort switch
        {
            "XValue" => points.OrderBy(p => p.Category, StringComparer.Ordinal).ToList(),
            "YValue" when settings.GetValueOrDefault("SortOrder") == "Descending" => points.OrderByDescending(p => p.Value).ToList(),
            "YValue" => points.OrderBy(p => p.Value).ToList(),
            _ => points.ToList(),
        };
    }

    /// <summary>原生系列先把每个纵坐标转成双精度数，再按组内点顺序相加，最后才格式化货币标签。</summary>
    private static ChartLayoutPoint Sum(string category, IEnumerable<ChartLayoutPoint> items)
    {
        double value = 0;
        foreach (var item in items) value += item.Value;
        return new() { Category = category, Value = value };
    }

    /// <summary>按当前报表区域读取分类日期并保留年份，避免跨年同月合并。</summary>
    /// <param name="category">图表的分类日期文本。</param>
    /// <returns>可按字典序排列的年月，非日期沿用原分类。</returns>
    private static string Month(string category) =>
        DateTime.TryParse(category, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.ToString("yyyy-MM", CultureInfo.InvariantCulture) : category;
}

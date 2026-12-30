using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>创建可独立绑定明细的紧凑折线图。空白模板不预填不存在的字段，保留一个待配置的系列。</summary>
    internal void AddSparkline() => AddComponent(new ChartObject
    {
        Name = CreateComponentName("Sparkline"), Title = string.Empty, Kind = ChartKind.Line,
        Left = 5, Top = 1, Width = 52.5, Height = 12.5,
        ShowLegend = false, ShowMajorGridLines = false, ShowMinorGridLines = false,
        DataSourceName = DefaultComponentSource(),
        Series = [new ChartSeriesDefinition { Name = "趋势", Color = "#0969da" }],
    });

    /// <summary>只向当前选中图表提交一次可撤销的修改；撤销或切换模板前的编辑器不能写回旧对象。</summary>
    /// <param name="chart">打开编辑器时选中的图表。</param>
    /// <param name="change">用户确认的设置。</param>
    internal void EditChart(ChartObject chart, Action<ChartObject> change)
    {
        if (IsBusy || chart.IsLocked || SelectedComponent != chart) return;
        CaptureEditSnapshot();
        change(chart);
        MarkChanged();
    }

    /// <summary>将已有单系列数值转为首个具名系列。新系列留空等待用户选择真实字段。</summary>
    /// <param name="chart">需要添加系列的图表。</param>
    internal void AddChartSeries(ChartObject chart)
    {
        string[] colors = ["#0969da", "#2da44e", "#bf8700", "#cf222e", "#8250df", "#1b7c83"];
        EditChart(chart, item => item.Series.Add(new ChartSeriesDefinition
        {
            Name = $"系列 {item.Series.Count + 1}",
            ValueExpression = item.Series.Count == 0 ? item.ValueExpression ?? string.Empty : string.Empty,
            Color = colors[item.Series.Count % colors.Length],
        }));
    }

    /// <summary>返回工具箱与属性面板统一使用的图形名称。</summary>
    /// <param name="kind">图表根类型或数据系列覆盖类型。</param>
    /// <returns>中文图形名称。保留未知类型的原值以便排查。</returns>
    internal static string ChartKindName(ChartKind kind) => kind switch
    {
        ChartKind.Bar => "柱状图",
        ChartKind.Line => "折线图",
        ChartKind.Pie => "饼图",
        ChartKind.Area => "面积图",
        ChartKind.StackedBar => "堆积柱状图",
        ChartKind.Doughnut => "环形图",
        ChartKind.Radar => "雷达图",
        ChartKind.HorizontalBar => "横向条形图",
        _ => kind.ToString(),
    };

    /// <summary>列出显式数据源的启用字段，嵌套同名列沿用表达式面板的长路径。仅使用字典，不取业务数据。</summary>
    /// <param name="sourceName">系列实际声明的源名或仪表所在带的行源名。</param>
    /// <returns>可直接写入表达式的限定字段引用，不猜测未绑定数据源。</returns>
    internal string[] ChartFields(string? sourceName)
    {
        if (!ReportFieldReference.CanQualifySource(sourceName) || Report.FindDataSource(sourceName) is not { Enabled: true } source)
            return [];
        return source.Fields.Where(field => field.Enabled && !string.IsNullOrWhiteSpace(field.Name))
            .Select(field => DesignerExpressionCatalog.FieldSnippet(source, field))
            .Where(text => !text.Contains("==", StringComparison.Ordinal) && text[1..^1].IndexOfAny(['[', ']', '\r', '\n']) < 0)
            .ToArray();
    }

    /// <summary>提交实际布局引擎支持的分组、统计和排序组合。更改排序时同时更新方向，一次撤销恢复整个组合。</summary>
    /// <param name="chart">属性面板当前选中的图表。</param>
    /// <param name="series">图表中要配置的实际数据系列。</param>
    /// <param name="groupBy">空串表示逐行绘制，XValue 按分类合并，Months 按年月合并。</param>
    /// <param name="function">对有数值的数据点求和或计数。</param>
    /// <param name="sort">空串保留首现顺序，支持分类升序和数值升降序。</param>
    internal void SetChartGrouping(ChartObject chart, ChartSeriesDefinition series, string groupBy, string function, string sort)
    {
        if (groupBy is not ("" or "XValue" or "Months") || function is not ("Sum" or "Count") ||
            sort is not ("" or "XValue" or "YValue" or "YValueDescending")) return;
        bool grouped = groupBy.Length != 0;
        SetChartOptions(chart, series, ("GroupBy", groupBy), ("GroupFunction", grouped ? function : null),
            ("SortBy", !grouped ? null : sort == "YValueDescending" ? "YValue" : sort),
            ("SortOrder", grouped && sort == "YValueDescending" ? "Descending" : null));
    }

    /// <summary>按当前主行和独立系列源建立等值筛选。两列必须来自各自的现有字典，避免把陈旧选择写到其他报表。</summary>
    /// <param name="chart">当前选中的图表。</param>
    /// <param name="series">需要按主行过滤的数据系列。</param>
    /// <param name="master">主表字段表达式。与明细字段同时传空时清除筛选。</param>
    /// <param name="detail">明细字段表达式。不能提交只有一端的关联。</param>
    internal void SetChartLink(ChartObject chart, ChartSeriesDefinition series, string? master, string? detail)
    {
        if (master is null && detail is null)
        {
            SetChartOptions(chart, series, ("Filter", null));
            return;
        }
        if (master is null || detail is null ||
            !ChartFields(GetSelectedRowExpressionContext().DataSourceName).Contains(master) ||
            !ChartFields(GetChartExpressionContext(chart, series).DataSourceName).Contains(detail)) return;
        SetChartOptions(chart, series, ("Filter", $"{master} == {detail}"));
    }

    /// <summary>按业务字段完成分组后取值最大的若干项。零恢复普通系列，排名外的小计颜色及文字可独立配置。</summary>
    internal void SetChartRanking(ChartObject chart, ChartSeriesDefinition series, int count, string? label, string? color)
    {
        if (count is < 0 or > 10000) return;
        SetChartOptions(chart, series, ("Collect", count == 0 ? null : "TopN"),
            ("CollectValue", count == 0 ? null : count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("CollectedItemText", count == 0 ? null : label), ("CollectedItemColor", count == 0 ? null : color));
    }

    /// <summary>以一次撤销操作更改绑定系列的标签、折线或调色板设置，仅开放有相应绘制实现的属性。</summary>
    internal void SetChartDisplay(ChartObject chart, ChartSeriesDefinition series, string option, string? value)
    {
        if (option == "DataLabel")
        {
            SetChartOptions(chart, series, ("DataLabel", value),
                ("PieLabelStyle", chart.Kind == ChartKind.Doughnut && value is not null ? "Outside" : null));
            return;
        }
        if (option is "PieLineColor" or "Palette" or "PieDrawingStyle" or "FastLine" or "TimeScale" or "StrokeWidth")
            SetChartOptions(chart, series, (option, value));
    }

    /// <summary>在单次撤销事务内只改动调用方指定的系列属性，保留导入模板的其他原生属性。</summary>
    /// <param name="chart">发起编辑时选中的图表。</param>
    /// <param name="series">仍应属于该图表的系列。</param>
    /// <param name="changes">需要写入的原生选项。空值移除对应键。</param>
    private void SetChartOptions(ChartObject chart, ChartSeriesDefinition series, params (string Key, string? Value)[] changes)
    {
        if (!chart.Series.Contains(series)) return;
        var settings = series.FrxOptions;
        if (changes.All(change => string.IsNullOrEmpty(change.Value)
            ? !settings.ContainsKey(change.Key) : settings.GetValueOrDefault(change.Key) == change.Value)) return;
        EditChart(chart, _ =>
        {
            foreach (var (key, value) in changes)
            {
                if (string.IsNullOrEmpty(value)) settings.Remove(key);
                else settings[key] = value;
            }
        });
    }
}

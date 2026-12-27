using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>获取当前图表/实际系列的声明源及历史回退说明；不借外层带或自动读取运行首表。</summary>
    /// <param name="chart">当前实际选中的图表。</param>
    /// <param name="series">可选的该图表实际系列。</param>
    /// <returns>声明源或未知及中文说明；不是实际取表结果。</returns>
    public (string? DataSourceName, string Description) GetChartExpressionContext(ChartObject chart, ChartSeriesDefinition? series = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (!ReferenceEquals(SelectedComponent, chart) || !ContainsRuntimeComponent(Report, chart)
            || (series is not null && !chart.Series.Any(item => ReferenceEquals(item, series))))
            return (null, "图表或系列不属于当前实际选中对象，数据源上下文未知。");
        string? source = ReportChartExpressionReferences.GetRequestedDataSource(chart, series);
        return (source, source is null
            ? "图表/系列未声明自有源，运行时按第一张可用表回退，不继承外层带；此处不猜字段，请明确选源并完整预览。"
            : "候选依据图表/系列声明源；历史规则在声明源找不到时仍可能回退第一张表，请修正缺源配置并验证完整预览。");
    }

    /// <summary>获取当前选中交叉表的独立表达式源；未指定时只说明历史首表回退，不借外层带或猜运行表。</summary>
    /// <param name="matrix">当前报告中实际选中的交叉表。</param>
    /// <returns>声明的非空内部源名及边界说明；未指定/外部对象返回空源，不取数。</returns>
    public (string? DataSourceName, string Description) GetMatrixExpressionContext(MatrixObject matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (!ReferenceEquals(SelectedComponent, matrix) || !ContainsRuntimeComponent(Report, matrix))
            return (null, "交叉表不属于当前选中对象，数据源上下文未知。");
        return string.IsNullOrWhiteSpace(matrix.DataSourceName)
            ? (null, "交叉表未设置自有数据源，运行时按第一张可用表回退，不继承外层带；此处不猜字段，请明确选择数据源并完整预览。")
            : (matrix.DataSourceName, "候选依据交叉表声明源；该源在运行时不存在时不会回退其他表，请用明确数据完整预览。");
    }

    /// <summary>获取选中带普通行表达式的设计期源及边界说明，供候选、引用检查和显式单行样例共用。</summary>
    /// <returns>唯一可确定的内部源名及中文说明；多源分组/无效父链保持空源，不读取任何业务行或改变绑定。</returns>
    public (string? DataSourceName, string Description) GetSelectedRowExpressionContext()
    {
        ReportBand? band = SelectedBand;
        ReportPage? page = Report.Pages.FirstOrDefault(item => item.Bands.Any(candidate => ReferenceEquals(candidate, band)));
        if (band is null || page is null) return (null, "尚未选择当前报告的报表带，字段上下文未知。");
        if (band.Kind == ReportBandKind.Child)
        {
            var owner = ReportBandExpressionReferences.GetChildRowOwner(page, band);
            return owner is null ? (null, "子带父链缺失、循环或不唯一，不能使用自身源名推断当前行。")
                : (owner.DataSourceName, $"子带继承父数据带 {owner.Name} 的行源，实际值以预览为准。");
        }
        if (band.Kind is ReportBandKind.GroupHeader or ReportBandKind.GroupFooter)
        {
            string[] sources = ReportBandExpressionReferences.GetGroupingDataBands(page).Select(root => root.DataSourceName!)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return sources.Length switch
            {
                1 => (sources[0], "分组行来自唯一根数据源；候选只按架构提供，实际组首末/重复页记录须完整预览。"),
                > 1 => (null, "分组涉及多个根数据源，不能确定唯一当前行；此处不混合字段候选，请用显式数据完整预览逐根验证。"),
                _ => (null, "分组没有可确定的有名根数据源，不能借组带自身源名推断当前行。"),
            };
        }
        return (band.DataSourceName, band.Kind == ReportBandKind.Data
            ? "候选依据当前数据带架构，实际值以预览为准。"
            : "本带不独立迭代数据行；源名仅用于架构提示，分页时当前行可能不同或为空，请验证完整预览。");
    }
}

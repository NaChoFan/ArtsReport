using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Components;

/// <summary>
/// 示例：使用同一份销售数据对比渲染全部 8 种内置商业图表。
/// 覆盖图表：柱状图、折线图、饼图、面积图、堆积柱状图、圆环图、雷达图、水平条形图。
/// </summary>
public static class SalesCharts
{
    /// <summary>
    /// 注册月度销售数据源，遍历 <see cref="ChartKind"/> 全部枚举值并两列排版输出 HTML。
    /// </summary>
    /// <param name="showLegend">是否在每个图表上显示图例。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含 8 种图表视觉对比的 HTML 字节数组。</returns>
    public static async Task<byte[]> CompareChartTypesAsync(
        bool showLegend = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白报表，声明 Sales 数据源字段结构并显式启用。
        using Report report = new();
        report.Clear();

        report.RegisterDataSchema("Sales",
        [
            new ReportDataField { Name = "Month", DataType = "String" },
            new ReportDataField { Name = "Amount", DataType = "Decimal" }
        ]).Enabled = true;

        // 第 2 步：绑定 4 个月份的销售额 JSON 数据。
        report.RegisterJsonData("Sales", """
            [
              { "Month": "一月", "Amount": 30 },
              { "Month": "二月", "Amount": 45 },
              { "Month": "三月", "Amount": 22 },
              { "Month": "四月", "Amount": 52 }
            ]
            """);

        // 第 3 步：为每一种 ChartKind 创建一个图表组件，按每行 2 列排列。
        var chartsBand = new ReportBand
        {
            Name = "ChartsBand",
            Kind = ReportBandKind.ReportTitle,
            Height = 265
        };

        ChartKind[] allKinds = Enum.GetValues<ChartKind>();
        for (int index = 0; index < allKinds.Length; index++)
        {
            ChartKind kind = allKinds[index];
            chartsBand.Components.Add(new ChartObject
            {
                Name = $"SalesChart_{kind}",
                Title = $"月销售额 · {kind}",
                Kind = kind,
                DataSourceName = "Sales",
                CategoryExpression = "[Fields.Month]",
                ValueExpression = "[Fields.Amount]",
                ShowLegend = showLegend,
                Left = (index % 2) * 95,
                Top = (index / 2) * 66,
                Width = 90,
                Height = 62
            });
        }

        report.Document.Pages.Add(new ReportPage { Bands = [chartsBand] });

        // 第 4 步：渲染输出 HTML。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Components;

/// <summary>
/// 示例：使用交叉表（<see cref="MatrixObject"/>）按门店与月份二维汇总销售额。
/// 适用场景：行列数量随业务数据动态展开的统计报表（透视表）。
/// </summary>
public static class SalesMatrix
{
    /// <summary>
    /// 声明门店与月份两个维度，自动求和同一门店同月的重复记录并输出行/列合计。
    /// </summary>
    /// <param name="showTotals">是否显示行合计与列合计。</param>
    /// <param name="emptyCellText">某门店在某月无销售记录时的占位文本（例如 <c>—</c>）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含动态展开二维交叉表的 HTML 字节数组（上海 01 月合计 42.00，总计 112.00）。</returns>
    public static async Task<byte[]> SummarizeByStoreAndMonthAsync(
        bool showTotals = true,
        string emptyCellText = "—",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白报表并注册 Sales 数据源结构。
        using Report report = new();
        report.Clear();

        report.RegisterDataSchema("Sales",
        [
            new ReportDataField { Name = "Store", DataType = "String" },
            new ReportDataField { Name = "Month", DataType = "String" },
            new ReportDataField { Name = "Amount", DataType = "Decimal" }
        ]).Enabled = true;

        // 第 2 步：绑定明细数据；注意“上海 · 01 月”有两笔记录（30 + 12），交叉表会自动聚合为 42.00。
        report.RegisterJsonData("Sales", """
            [
              { "Store": "上海", "Month": "01", "Amount": 30 },
              { "Store": "上海", "Month": "01", "Amount": 12 },
              { "Store": "上海", "Month": "02", "Amount": 50 },
              { "Store": "杭州", "Month": "02", "Amount": 20 }
            ]
            """);

        // 第 3 步：配置 MatrixObject 行维度、列维度、聚合度量与格式化规则。
        var matrix = new MatrixObject
        {
            Name = "MonthlySalesMatrix",
            Width = 180,
            Height = 60,
            DataSourceName = "Sales",
            RowExpression = "[Fields.Store]",
            ColumnExpression = "[Fields.Month]",
            ValueExpression = "[Fields.Amount]",
            AggregateKind = MatrixAggregateKind.Sum,
            ValueFormat = "0.00",
            ShowRowTotals = showTotals,
            ShowColumnTotals = showTotals,
            CornerText = "门店 / 月份",
            TotalText = "合计",
            EmptyCellText = emptyCellText
        };

        report.Document.Pages.Add(new ReportPage
        {
            Bands =
            [
                new ReportBand
                {
                    Name = "SummaryBand",
                    Kind = ReportBandKind.ReportSummary,
                    Height = 70,
                    Components = [matrix]
                }
            ]
        });

        // 第 4 步：渲染输出 HTML。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

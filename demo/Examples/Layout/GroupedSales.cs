using System.Globalization;
using System.IO;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：在数据带上配置过滤、排序、分组头尾、分组小计（<see cref="ReportTotal"/>）及高金额条件高亮。
/// 适用场景：按商品/部门分类汇总的财务对账单与销售统计表。
/// </summary>
public static class GroupedSales
{
    /// <summary>
    /// 剔除零数量退单记录，按商品名称升序排序并分组，每组末尾打印小计后清零，并高亮达到阈值的金额行。
    /// </summary>
    /// <param name="highlightThreshold">金额高亮阈值（元）；单行金额大于或等于该值时单元格显示暖黄色底色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含分组小计（笔记本 45、签字笔 12）与条件高亮的 HTML 字节数组。</returns>
    public static async Task<byte[]> CalculateProductSubtotalsAsync(
        decimal highlightThreshold = 30m,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售单模板并绑定含重复商品与零数量退单的原始数据。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.RegisterJsonData("Items", """
            [
              { "Name": "笔记本", "Quantity": 2, "Price": 15, "Amount": 30 },
              { "Name": "签字笔", "Quantity": 3, "Price": 4,  "Amount": 12 },
              { "Name": "笔记本", "Quantity": 1, "Price": 15, "Amount": 15 },
              { "Name": "退单",   "Quantity": 0, "Price": 10, "Amount": 0  }
            ]
            """);
        report.SetParameter("Caption", "按商品名称分组汇总");

        // 第 2 步：配置明细带过滤（跳过零数量退单）与排序（分组前必须按分组字段排序使同类连续）。
        ReportPage page = report.Document.Pages.Single();
        ReportBand detailsBand = page.Bands.Single(band => band.Kind == ReportBandKind.Data);
        detailsBand.FilterExpression = "[Fields.Quantity] > 0";
        detailsBand.SortExpression = "[Fields.Name]";
        detailsBand.SortDirection = ReportSortDirection.Ascending;

        // 第 3 步：为金额文本框追加条件格式，达到指定阈值时显示高亮背景色。
        var amountText = (TextObject)detailsBand.Components.Single(component => component.Name == "Amount");
        amountText.ConditionalFormats.Add(new ReportConditionalFormat
        {
            Condition = $"[Fields.Amount] >= {highlightThreshold.ToString(CultureInfo.InvariantCulture)}",
            Background = "#FFE6AC"
        });

        // 第 4 步：在明细带前插入分组头，在页面末尾添加分组尾，并声明分组级运行汇总 Totals.Sales。
        page.Bands.Insert(page.Bands.IndexOf(detailsBand), new ReportBand
        {
            Name = "ProductGroupHeader",
            Kind = ReportBandKind.GroupHeader,
            GroupExpression = "[Fields.Name]",
            Height = 4
        });

        page.Bands.Add(new ReportBand
        {
            Name = "ProductGroupFooter",
            Kind = ReportBandKind.GroupFooter,
            GroupHeaderName = "ProductGroupHeader",
            Height = 12,
            Components =
            [
                new TextObject
                {
                    Name = "GroupSubtotalText",
                    Text = "本组小计 [Totals.Sales]",
                    Width = 180,
                    Height = 10,
                    Bold = true
                }
            ]
        });

        report.Document.Totals.Add(new ReportTotal
        {
            Name = "Sales",
            TotalType = ReportTotalKind.Sum,
            Expression = "[Fields.Amount]",
            EvaluatorBandName = detailsBand.Name,
            PrintOnBandName = "ProductGroupFooter",
            ResetAfterPrint = true
        });

        // 第 5 步：渲染并返回 HTML 结果。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

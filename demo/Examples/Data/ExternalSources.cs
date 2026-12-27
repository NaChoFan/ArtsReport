using System.IO;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using Microsoft.Data.Sqlite;

namespace Demo.Examples.Data;

/// <summary>
/// 示例：使用 <see cref="ReportDataService"/> 统一解析 CSV、XML、REST 接口与 SQLite 数据库四种数据源。
/// 适用场景：一张汇总报表需要同时整合多渠道异构数据，且数据访问完全由宿主受控注入。
/// </summary>
public static class ExternalSources
{
    /// <summary>
    /// 离线解析门店 CSV、仓库 XML、网店 REST 模拟回调和收银台内存 SQLite 四路数据，合并后渲染销售明细 HTML。
    /// </summary>
    /// <param name="cashierAmount">传入 SQL 参数 <c>@amount</c> 的收银台测试金额（元），用于演示参数化 SQL 查询。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>合并四个渠道数据后的 HTML 字节数组。</returns>
    public static async Task<byte[]> MergeSalesChannelsAsync(
        int cashierAmount = 18,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售单输出模板。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        // 第 2 步：声明四种异构数据源定义（CSV、XML、REST、参数化 SQL）。
        var channelDocument = new ReportDocument
        {
            DataSources =
            [
                new ReportDataSource { Name = "门店", Kind = ReportDataSourceKind.Csv },
                new ReportDataSource { Name = "仓库", Kind = ReportDataSourceKind.Xml, Query = "Items/Item" },
                new ReportDataSource { Name = "网店", Kind = ReportDataSourceKind.Rest, Source = "https://example.invalid/items" },
                new ReportDataSource
                {
                    Name = "收银台",
                    Kind = ReportDataSourceKind.Sql,
                    Query = "SELECT '便签纸' AS Name, @amount AS Amount",
                    Parameters =
                    [
                        new ReportDataParameter
                        {
                            Name = "@amount",
                            DataType = "Int32",
                            DefaultValue = cashierAmount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        }
                    ]
                }
            ]
        };

        // 第 3 步：通过 ReportDataResolveOptions 由宿主安全提供内联数据、受控 REST 委托与数据库连接工厂（全程离线运行）。
        var resolveOptions = new ReportDataResolveOptions
        {
            InlineCsvSources = { ["门店"] = "Name,Amount\n笔记本,30" },
            InlineXmlSources = { ["仓库"] = "<Items><Item><Name>签字笔</Name><Amount>12</Amount></Item></Items>" },
            SendRestRequest = (_, _) => Task.FromResult("""[{"Name":"文件夹","Amount":20}]"""),
            CreateDbConnection = _ => new SqliteConnection("Data Source=:memory:")
        };

        // 第 4 步：执行统一数据解析，将四个结果表汇总投影为模板所需的 Items 集合并渲染 HTML。
        ReportExecutionContext resolvedContext = await new ReportDataService()
            .ResolveAsync(channelDocument, resolveOptions, cancellationToken)
            .ConfigureAwait(false);

        var mergedOrders = resolvedContext.Tables.SelectMany(table => table.Rows.Select(row =>
        {
            decimal amount = Convert.ToDecimal(row.Get("Amount"));
            return new
            {
                Name = $"{table.Name} · {row.Get("Name")}",
                Quantity = 1,
                Price = amount,
                Amount = amount
            };
        }));

        report.RegisterData(mergedOrders, "Items");
        report.SetParameter("Caption", "各渠道销售明细汇总（CSV / XML / REST / SQL）");

        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

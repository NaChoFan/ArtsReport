using System.Data;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Data;

/// <summary>
/// 示例：使用 <see cref="DataSet"/> 与 <see cref="DataRelation"/> 构建主从关联报表。
/// 适用场景：一个客户/门店下挂载多笔订单，报表自动按外键只列出属于当前主记录的明细行。
/// </summary>
public static class CustomerOrders
{
    /// <summary>
    /// 创建客户表与订单表并建立外键关系，编程方式配置父子数据带（Master-Detail），最终输出 HTML 报表。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含“上海门店（AR-001、AR-003）”和“杭州门店（AR-002）”主从层级关系的 HTML 字节数组。</returns>
    public static async Task<byte[]> PrintOrdersByCustomerAsync(CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白报表对象，准备以纯代码方式构建主从模板。
        using Report report = new();
        report.Clear();

        // 第 2 步：准备包含 Customers（主表）和 Orders（子表）的 DataSet，并声明外键关系 Purchases。
        using var dataSet = new DataSet("Sales");

        DataTable customersTable = dataSet.Tables.Add("Customers");
        DataColumn customerIdColumn = customersTable.Columns.Add("Id", typeof(int));
        customersTable.Columns.Add("Name", typeof(string));
        customersTable.Rows.Add(1, "上海门店");
        customersTable.Rows.Add(2, "杭州门店");

        DataTable ordersTable = dataSet.Tables.Add("Orders");
        DataColumn buyerIdColumn = ordersTable.Columns.Add("Buyer", typeof(int));
        ordersTable.Columns.Add("Number", typeof(string));
        ordersTable.Rows.Add(1, "AR-001");
        ordersTable.Rows.Add(2, "AR-002");
        ordersTable.Rows.Add(1, "AR-003");

        dataSet.Relations.Add("Purchases", customerIdColumn, buyerIdColumn);

        // 第 3 步：将整个 DataSet 注册到报表，并显式启用生成的数据关系（出于安全默认，新关系需显式开启）。
        report.RegisterData(dataSet, "Sales", enableAllTables: true);

        ReportDataRelation relation = report.Document.DataRelations.Single();
        relation.Enabled = true;

        // 第 4 步：创建主数据带（客户）和子数据带（订单），通过 ParentBandName 和 RelationName 绑定主从关系。
        var customerBand = new ReportBand
        {
            Name = "CustomerBand",
            Kind = ReportBandKind.Data,
            DataSourceName = relation.ParentDataSourceName,
            Height = 12,
            Components =
            [
                new TextObject
                {
                    Name = "StoreName",
                    Text = "[Fields.Name]",
                    Bold = true,
                    Width = 150,
                    Height = 10
                }
            ]
        };

        var orderBand = new ReportBand
        {
            Name = "OrderBand",
            Kind = ReportBandKind.Data,
            DataSourceName = relation.ChildDataSourceName,
            ParentBandName = customerBand.Name,
            RelationName = relation.Name,
            Height = 10,
            Components =
            [
                new TextObject
                {
                    Name = "OrderNumber",
                    Text = "[Fields.Number]",
                    Left = 10,
                    Width = 140,
                    Height = 8
                }
            ]
        };

        report.Document.Pages.Add(new ReportPage { Bands = [customerBand, orderBand] });

        // 第 5 步：渲染主从报表为 HTML 字节。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

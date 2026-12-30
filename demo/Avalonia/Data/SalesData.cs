using System.Data;

namespace Demo.Avalonia.Data;

/// <summary>模拟业务系统传入的销售数据。示例模板通过 Sales.Items 引用这张表。</summary>
internal static class SalesData
{
    /// <summary>构造两行示例商品。实际接入可直接使用业务查询返回的数据集。</summary>
    /// <returns>由调用方在报表操作结束后释放的数据集，Amount 为行金额，单位为元。</returns>
    internal static DataSet Create()
    {
        var data = new DataSet("Sales");
        var items = data.Tables.Add("Items");
        items.Columns.Add("Name", typeof(string));
        items.Columns.Add("Quantity", typeof(int));
        items.Columns.Add("Amount", typeof(decimal));
        // 随附模板没有预定义单价，打开设计器后可从 Items 拖入明细带。
        items.Columns.Add("UnitPrice", typeof(decimal));
        items.Rows.Add("精装笔记本", 2, 30.00m, 15.00m);
        items.Rows.Add("中性签字笔", 3, 12.00m, 4.00m);
        return data;
    }
}

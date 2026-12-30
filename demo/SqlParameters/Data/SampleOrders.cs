using System.Data;

namespace Demo.SqlParameters.Data;

/// <summary>提供离线排版使用的合成订单，不读取报表连接或业务库。</summary>
internal static class SampleOrders
{
    /// <summary>按窗体条件构造模拟明细。接入业务时可将返回值换成宿主已准备好的同名数据表集合。</summary>
    /// <param name="orderId">示例订单编号，用于选择长名称或短名称商品。</param>
    /// <param name="minQuantity">最少件数，筛选后即使没有行也保留 Items 表结构。</param>
    /// <returns>由调用方释放的设计用数据集。Amount 为该行总金额，单位为元。</returns>
    internal static DataSet Create(int orderId, int minQuantity)
    {
        var data = new DataSet("Sales");
        var items = data.Tables.Add("Items");
        items.Columns.Add("Name", typeof(string));
        items.Columns.Add("Quantity", typeof(int));
        items.Columns.Add("Amount", typeof(decimal));

        // 使用不同于 sales.db 的商品，切换到业务预览时可以直接辨别取数来源。
        (int OrderId, string Name, int Quantity, decimal Amount)[] samples =
        [
            (1001, "模拟 · A4 双面加厚文件袋（蓝色）", 2, 16.80m),
            (1001, "模拟 · 金属书签", 3, 18.00m),
            (1002, "模拟 · 便携印章", 4, 99.60m),
            (1002, "模拟 · 印台", 1, 12.50m)
        ];
        foreach (var row in samples)
            if (row.OrderId == orderId && row.Quantity >= minQuantity)
                items.Rows.Add(row.Name, row.Quantity, row.Amount);

        return data;
    }
}

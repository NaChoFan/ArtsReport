using System.Data;
using System.IO;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Data;

/// <summary>
/// 示例：使用 <see cref="DataTable"/> 与 <see cref="DataView"/> 筛选业务明细后渲染报表。
/// 适用场景：传统 ADO.NET 项目按条件过滤内存表数据后再交付报表引擎排版。
/// </summary>
public static class FilteredOrders
{
    /// <summary>
    /// 构造商品明细表并按最低单价过滤，只将符合条件的记录绑定到 <c>Items</c> 数据源并输出 HTML。
    /// </summary>
    /// <param name="minUnitPrice">最低单价过滤阈值（元）；仅单价大于或等于该值的商品会出现在报表中。</param>
    /// <param name="caption">报表标题参数，覆盖模板默认标题。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含筛选后商品明细的 HTML UTF-8 字节数组。</returns>
    public static async Task<byte[]> PrintSelectedOrdersAsync(
        decimal minUnitPrice = 10m,
        string caption = "单价满 10 元的商品明细",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载销售发货单模板（内部已声明 Items 数据源和 Caption 参数）。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        // 第 2 步：构造示例 DataTable；列名与模板字段 Name、Quantity、Price、Amount 保持一致。
        using var itemsTable = new DataTable("Items");
        itemsTable.Columns.Add("Name", typeof(string));
        itemsTable.Columns.Add("Quantity", typeof(int));
        itemsTable.Columns.Add("Price", typeof(decimal));
        itemsTable.Columns.Add("Amount", typeof(decimal));

        itemsTable.Rows.Add("精装笔记本", 2, 15m, 30m);
        itemsTable.Rows.Add("中性签字笔", 3, 4m, 12m);
        itemsTable.Rows.Add("铝合金支架", 1, 68m, 68m);

        // 第 3 步：使用 DataView.RowFilter 过滤数据行；注册 DataView 后，报表引擎仅遍历筛选结果。
        using var filteredView = new DataView(itemsTable)
        {
            RowFilter = $"Price >= {minUnitPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
        };

        report.RegisterData(filteredView, "Items");
        report.SetParameter("Caption", caption);

        // 第 4 步：直接渲染为 HTML 字节，可供浏览器预览或桌面展示。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

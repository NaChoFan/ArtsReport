using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Data;

/// <summary>
/// 示例：直接绑定嵌套业务对象图（订单及其 <c>Lines</c> 子集合），无需手工拆表或拼接外键。
/// 适用场景：DDD / ORM 领域模型直接传入报表引擎渲染主从明细。
/// </summary>
public static class NestedOrders
{
    /// <summary>
    /// 从 JSON 字符串加载声明了对象路径引用的模板，注册带子集合的订单对象数组，并渲染为主从 HTML 报表。
    /// </summary>
    /// <param name="maxNestingLevel">最大对象图展开深度；2 表示展开订单本身及其直接子集合 <c>Lines</c>，防止无限递归。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>按订单号分组列出各自商品明细的 HTML 字节数组。</returns>
    public static async Task<byte[]> BindOrderLinesAsync(
        int maxNestingLevel = 2,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板。referenceName 声明对象注册名与属性路径，name 为模板内部数据带引用的短名称。
        const string templateJson = """
            {
              "dataSources": [
                { "name": "Orders", "referenceName": "Shop.Orders", "fields": [{ "name": "Number" }] },
                { "name": "Items", "referenceName": "Shop.Orders.Lines", "fields": [{ "name": "Product" }] }
              ],
              "pages": [{
                "bands": [
                  {
                    "name": "OrderBand",
                    "kind": "Data",
                    "dataSourceName": "Orders",
                    "height": 12,
                    "components": [{ "$type": "text", "name": "Number", "width": 120, "height": 10, "bold": true, "text": "[Fields.Number]" }]
                  },
                  {
                    "name": "DetailBand",
                    "kind": "Data",
                    "parentBandName": "OrderBand",
                    "dataSourceName": "Items",
                    "height": 10,
                    "components": [{ "$type": "text", "name": "Product", "left": 10, "width": 120, "height": 8, "text": "[Fields.Product]" }]
                  }
                ]
              }]
            }
            """;

        using Report report = await Report.FromStringAsync(templateJson, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // 第 2 步：构造带嵌套子集合（Lines）的业务对象列表。
        var orders = new[]
        {
            new
            {
                Number = "AR-001",
                Lines = new[]
                {
                    new { Product = "精装笔记本" },
                    new { Product = "中性签字笔" }
                }
            },
            new
            {
                Number = "AR-002",
                Lines = new[]
                {
                    new { Product = "便利贴" }
                }
            }
        };

        // 第 3 步：按模板中的 referenceName（Shop.Orders）注册对象，并通过 maxNestingLevel 控制展开深度。
        report.RegisterData(orders, "Shop.Orders", maxNestingLevel: maxNestingLevel);

        // 第 4 步：渲染并返回 HTML 结果。
        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

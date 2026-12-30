namespace Demo.Warehouse.Models;

/// <summary>一张已过账的库存单，列表、数据注入和重打均使用这份单头及其完整明细。</summary>
/// <param name="Number">单据号，也是报表参数查询的唯一键。</param>
/// <param name="IsInbound">采购入库为真，销售出库为假。</param>
/// <param name="Date">过账日期，使用 yyyy-MM-dd 格式。</param>
/// <param name="Partner">采购供应商或销售客户。</param>
/// <param name="Warehouse">实际收发货的仓库。</param>
/// <param name="Operator">经办人姓名。</param>
/// <param name="Remark">收发货备注，无备注时为空字符串。</param>
/// <param name="Lines">按录入顺序排列的全部成交明细。</param>
public sealed record StockDocument(
    string Number, bool IsInbound, string Date, string Partner, string Warehouse,
    string Operator, string Remark, IReadOnlyList<StockLine> Lines)
{
    /// <summary>根据实际出入库方向显示的单据标题。</summary>
    public string Title => IsInbound ? "采购入库单" : "销售出库单";

    /// <summary>单内全部明细数量之和，跨页时仍表示整单总数。</summary>
    public int TotalQuantity => Lines.Sum(line => line.Quantity);

    /// <summary>本单成交金额合计，单位为元，入库和出库均为正向金额。</summary>
    public decimal TotalAmount => Lines.Sum(line => line.Amount);
}

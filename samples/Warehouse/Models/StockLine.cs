namespace Demo.Warehouse.Models;

/// <summary>一行已过账的采购或销售明细，后续重新打印沿用成交时的单价。</summary>
/// <param name="LineNo">单内序号，从 1 开始。</param>
/// <param name="Sku">用于关联库存台账的商品编码。</param>
/// <param name="Name">成交时的商品名称。</param>
/// <param name="Spec">成交时的商品规格。</param>
/// <param name="Unit">成交时的计量单位。</param>
/// <param name="Quantity">入库或出库数量，均显示为正整数。</param>
/// <param name="UnitPrice">成交单价，单位为元，保留到分。</param>
public sealed record StockLine(
    int LineNo, string Sku, string Name, string Spec, string Unit, int Quantity, decimal UnitPrice)
{
    /// <summary>本行金额，单位为元，使用十进制运算与库存台账的整数分对应。</summary>
    public decimal Amount => Quantity * UnitPrice;
}

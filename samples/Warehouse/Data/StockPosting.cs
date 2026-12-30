using Demo.Warehouse.Models;

namespace Demo.Warehouse.Data;

/// <summary>过账前冻结的业务输入，初始化示例和人工开单走同一套库存规则。</summary>
/// <param name="Inbound">入库为真，出库为假。</param>
/// <param name="Partner">供应商或客户。</param>
/// <param name="Operator">经办人。</param>
/// <param name="Date">单据的本地业务日期。</param>
/// <param name="Remark">本次收发货说明。</param>
/// <param name="Entries">需要依次过账的商品、数量和单价。</param>
internal sealed record StockPosting(
    bool Inbound, string Partner, string Operator, DateOnly Date, string Remark, IReadOnlyList<StockEntry> Entries)
{
    /// <summary>在写单前验证单内全部输入，保证数量适合应用整数类型，金额适合 SQLite 的整数分。</summary>
    /// <exception cref="ArgumentException">往来单位、经办人或明细缺失，或数量、单价、金额不合法。</exception>
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Partner) || string.IsNullOrWhiteSpace(Operator))
        {
            throw new ArgumentException("请填写往来单位和经办人。");
        }

        if (Entries.Count == 0)
        {
            throw new ArgumentException("请至少添加一行商品。");
        }

        long totalQuantity = 0;
        decimal totalAmount = 0;
        foreach (StockEntry entry in Entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Sku) || entry.Quantity <= 0)
            {
                throw new ArgumentException("请选择商品并填写正整数数量。");
            }

            if (entry.UnitPrice <= 0 || entry.UnitPrice > long.MaxValue / 100m ||
                decimal.Round(entry.UnitPrice, 2) != entry.UnitPrice)
            {
                throw new ArgumentException($"商品 {entry.Sku} 的单价必须大于零，最多两位小数。");
            }

            totalQuantity += entry.Quantity;
            totalAmount += entry.Quantity * entry.UnitPrice;
            if (totalQuantity > int.MaxValue || totalAmount > long.MaxValue / 100m)
            {
                throw new ArgumentException("整单数量或金额过大，请拆单后再提交。");
            }
        }
    }
}

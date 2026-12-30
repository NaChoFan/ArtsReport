namespace Demo.Warehouse.Models;

/// <summary>录单界面交给仓库的单行输入，商品描述和库存必须重新从商品档案中读取。</summary>
/// <param name="Sku">库存商品的唯一编码。</param>
/// <param name="Quantity">本次变动的正整数数量，方向由整张单据决定。</param>
/// <param name="UnitPrice">本次成交单价，单位为元，最多两位小数。</param>
public sealed record StockEntry(string Sku, int Quantity, decimal UnitPrice);

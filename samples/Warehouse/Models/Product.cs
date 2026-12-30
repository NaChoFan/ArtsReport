namespace Demo.Warehouse.Models;

/// <summary>新建单据时选用的商品，库存是读取时的快照，实际出库以提交时的余额为准。</summary>
/// <param name="Sku">商品编码，同一仓库内唯一。</param>
/// <param name="Name">商品的简明名称。</param>
/// <param name="Spec">用于区分包装及型号的规格。</param>
/// <param name="Unit">计量单位，每个单位对应一个整数数量。</param>
/// <param name="Stock">当前可用数量，已包含全部过账记录。</param>
/// <param name="UnitPrice">录单默认单价，单位为元，可在录单时另行定价。</param>
public sealed record Product(string Sku, string Name, string Spec, string Unit, int Stock, decimal UnitPrice);

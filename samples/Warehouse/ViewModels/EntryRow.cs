using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Demo.Warehouse.Models;

namespace Demo.Warehouse.ViewModels;

/// <summary>录入中的商品行，暂时保留未完成的数字文本，避免无效输入沿用上一次有效值。</summary>
internal sealed class EntryRow : ObservableObject
{
    private readonly Action _refresh;
    private string _quantity = "1";
    private string _price;

    /// <summary>以商品的参考价格初始化订单行，库存为打开单据时的快照。</summary>
    /// <param name="product">商品档案。</param>
    /// <param name="refresh">重算整单合计的回调。</param>
    public EntryRow(Product product, Action refresh)
    {
        Product = product;
        _price = product.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture);
        _refresh = refresh;
    }

    /// <summary>所选商品和该商品的可用数量。</summary>
    public Product Product { get; }

    /// <summary>正整数数量的输入文本，空白或溢出时不允许过账。</summary>
    public string Quantity
    {
        get => _quantity;
        set { if (SetProperty(ref _quantity, value)) Recalculate(); }
    }

    /// <summary>按元输入的成交单价，最多两位小数。</summary>
    public string Price
    {
        get => _price;
        set { if (SetProperty(ref _price, value)) Recalculate(); }
    }

    /// <summary>当前可计算的小计，非法输入时为空。</summary>
    public decimal? Amount => Parse() is { } item ? item.Quantity * item.UnitPrice : null;

    /// <summary>将有效输入转换为业务层过账明细。</summary>
    /// <returns>数量或价格无效时返回空。</returns>
    public StockEntry? Parse() =>
        int.TryParse(Quantity, NumberStyles.None, CultureInfo.InvariantCulture, out int qty) && qty > 0 &&
        decimal.TryParse(Price, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal price) &&
        price is > 0 and <= 99999999.99m && decimal.Round(price, 2) == price
            ? new StockEntry(Product.Sku, qty, price) : null;

    /// <summary>同步行金额与底部单据合计。</summary>
    private void Recalculate()
    {
        OnPropertyChanged(nameof(Amount));
        _refresh();
    }
}

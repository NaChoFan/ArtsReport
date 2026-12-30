using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Demo.Warehouse.Data;
using Demo.Warehouse.Models;

namespace Demo.Warehouse.ViewModels;

/// <summary>新建采购入库单或销售出库单，只有确认过账时才写业务库。</summary>
internal sealed class EntryViewModel : ObservableObject
{
    private readonly WarehouseStore _store;
    private readonly bool _inbound;
    private Product? _product;
    private string _error = "";

    /// <summary>准备可用商品清单和新单操作。</summary>
    /// <param name="store">实际过账所用的仓库。</param>
    /// <param name="inbound">采购入库为真，销售出库为假。</param>
    public EntryViewModel(WarehouseStore store, bool inbound)
    {
        _store = store;
        _inbound = inbound;
        Products = store.ListProducts();
        SelectedProduct = Products.FirstOrDefault(p => inbound || p.Stock > 0);
        AddCommand = new RelayCommand(Add);
        RemoveCommand = new RelayCommand<EntryRow>(row =>
        {
            if (row != null) Rows.Remove(row);
            Refresh();
        });
        PostCommand = new RelayCommand(Post);
    }

    /// <summary>过账成功后通知视图关闭对话框。</summary>
    public event Action? Completed;
    /// <summary>当前录入单据的方向和标题。</summary>
    public string Title => _inbound ? "新建采购入库单" : "新建销售出库单";
    /// <summary>不同业务方向对应的往来单位名称。</summary>
    public string PartnerLabel => _inbound ? "供应商" : "客户";
    /// <summary>过账按钮文字，说明库存变动方向。</summary>
    public string PostLabel => _inbound ? "确认入库" : "确认出库";
    /// <summary>可选择的全部商品，包含实时读取的库存快照。</summary>
    public IReadOnlyList<Product> Products { get; }
    /// <summary>下拉列表中的待添加商品。</summary>
    public Product? SelectedProduct { get => _product; set => SetProperty(ref _product, value); }
    /// <summary>单据往来单位，过账时必填。</summary>
    public string Partner { get; set; } = "";
    /// <summary>本单经办人，过账时必填。</summary>
    public string OperatorName { get; set; } = "林晓";
    /// <summary>可在单据合计下方打印的收发货备注。</summary>
    public string Remark { get; set; } = "";
    /// <summary>录入顺序即为报表明细顺序。</summary>
    public ObservableCollection<EntryRow> Rows { get; } = [];
    /// <summary>未完成录入或库存不足时的提示。</summary>
    public string Error { get => _error; private set => SetProperty(ref _error, value); }
    /// <summary>所有有效行的小计总和，含错误行时不显示金额。</summary>
    public string Total => Rows.Any(r => r.Amount is null) ? "请核对数量和单价" : $"共 {Rows.Count} 种商品    合计  ¥ {Rows.Sum(r => r.Amount):N2}";
    /// <summary>提交成功后的新单，取消时为空。</summary>
    public StockDocument? Posted { get; private set; }
    /// <summary>添加所选商品，禁止重复录入同一 SKU。</summary>
    public ICommand AddCommand { get; }
    /// <summary>删除当前编辑行，不影响已过账的库存。</summary>
    public ICommand RemoveCommand { get; }
    /// <summary>验证所有行并在一个事务内调整库存。</summary>
    public ICommand PostCommand { get; }

    /// <summary>将所选商品加入录入表，默认切换到下一种未添加的商品。</summary>
    private void Add()
    {
        if (SelectedProduct is not { } item) return;
        if (Rows.Any(row => row.Product.Sku == item.Sku))
        {
            Error = "商品已添加，请直接修改该行的数量。";
            return;
        }
        Rows.Add(new EntryRow(item, Refresh));
        SelectedProduct = Products.FirstOrDefault(p => (_inbound || p.Stock > 0) && Rows.All(row => row.Product.Sku != p.Sku));
        Refresh();
    }

    /// <summary>用户编辑后移除旧提示，通知视图刷新合计。</summary>
    private void Refresh()
    {
        Error = "";
        OnPropertyChanged(nameof(Total));
    }

    /// <summary>重读所有输入，业务层在同一个事务内再次检查库存，失败时保留草稿。</summary>
    private void Post()
    {
        if (Posted is not null) return;
        try
        {
            if (string.IsNullOrWhiteSpace(Partner) || string.IsNullOrWhiteSpace(OperatorName))
                throw new InvalidOperationException($"请填写{PartnerLabel}和经办人。");
            if (Rows.Count == 0) throw new InvalidOperationException("请添加至少一种商品。");
            var items = Rows.Select(row => row.Parse() ?? throw new InvalidOperationException(
                $"{row.Product.Name} 的数量应为正整数，单价应为正数且最多两位小数。")).ToArray();
            Posted = _store.Post(_inbound, Partner.Trim(), OperatorName.Trim(), items, Remark);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return;
        }
        Completed?.Invoke();
    }
}

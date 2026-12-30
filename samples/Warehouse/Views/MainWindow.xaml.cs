using System.Windows;

namespace Demo.Warehouse.Views;

/// <summary>采购入库与销售出库单据工作台。</summary>
public partial class MainWindow : Window
{
    /// <summary>载入窗口布局，数据上下文由调用方提供。</summary>
    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }
}

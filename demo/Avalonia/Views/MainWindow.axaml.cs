using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ArtsReport.Printing.Core;
using Demo.Avalonia.Data;
using Report = ArtsReport.Avalonia.Report;

namespace Demo.Avalonia.Views;

/// <summary>每个按钮都重新加载所选模板，设计后可直接预览保存的结果。</summary>
public partial class MainWindow : Window
{
    /// <summary>默认选中随程序部署的模板，启动时不会打开文件或访问打印机。</summary>
    public MainWindow()
    {
        InitializeComponent();
        FilePath.Text = Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json");
    }

    /// <summary>选择本地报表文件，取消时保留原选择。</summary>
    private async void SelectFile_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择报表文件",
                FileTypeFilter = [new FilePickerFileType("报表文件") { Patterns = ["*.json", "*.xml", "*.frx"] }]
            });
            using var file = files.FirstOrDefault();
            if (file is null) return;

            FilePath.Text = file.TryGetLocalPath() ?? throw new IOException("请选择本地报表文件。");
            Status.Text = "";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    /// <summary>打开现有模板或从空白页开始设计，点击保存才写入指定文件。</summary>
    private async void Design_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadOrCreateAsync(FilePath.Text!);
            using var data = SalesData.Create();
            // 左侧“数据”页可拖放表字段，F5 使用同一数据集预览。
            report.RegisterData(data, "Sales", enableAllTables: true);
            await report.DesignAsync();
            Status.Text = "设计器已关闭。";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    /// <summary>在产品自带的预览窗口中查看当前模板。</summary>
    private async void Preview_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadAsync(FilePath.Text!);
            // 数据集中的 Items 表对应模板数据源 Sales.Items。
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            await report.ShowAsync();
            Status.Text = "预览已关闭。";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    /// <summary>选择一台打印机，确认后才提交。</summary>
    private async void Print_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadAsync(FilePath.Text!);
            var printers = await report.GetPrintersAsync();
            if (printers.Count == 0)
            {
                Status.Text = "未找到可用的打印机。";
                return;
            }

            string? preferred = report.DefaultPrinterName ?? printers.FirstOrDefault(p => p.IsDefault)?.Name;
            var dialog = new PrintConfirmation(printers.Select(p => p.Name), preferred);
            string? name = await dialog.ShowDialog<string?>(this);
            if (name is null)
            {
                Status.Text = "已取消打印。";
                return;
            }

            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            var result = await report.PrintAsync(new PrintOptions { PrinterName = name });
            Status.Text = result.Message;
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    /// <summary>按代码指定或默认队列静默打印一份，避免文件型打印机弹出另存窗口。</summary>
    private async void SilentPrint_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadAsync(FilePath.Text!);
            // 本次可以直接填写真实队列名。未指定时交给报表及系统的默认设置。
            var options = new PrintOptions { PrinterName = null };
            // 先按本次指定、模板、系统默认的次序锁定队列，再排除常见文件型设备。
            string? preferred = options.PrinterName ?? report.DefaultPrinterName;
            var printer = (await report.GetPrintersAsync()).FirstOrDefault(p => preferred is null
                ? p.IsDefault : string.Equals(p.Name, preferred, StringComparison.OrdinalIgnoreCase));
            if (printer is null || printer.Name.Contains("PDF", StringComparison.OrdinalIgnoreCase)
                || printer.Name.Contains("XPS", StringComparison.OrdinalIgnoreCase))
            {
                Status.Text = "请核对报表或系统默认打印机，或使用普通打印选择实体设备。";
                return;
            }

            options.PrinterName = printer.Name;
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            var result = await report.PrintAsync(options);
            Status.Text = result.Message;
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }
}

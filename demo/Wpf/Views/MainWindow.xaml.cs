using System.IO;
using System.Printing;
using System.Windows;
using Microsoft.Win32;
using Demo.Wpf.Data;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Wpf.Views;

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
    private void SelectFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "报表文件|*.json;*.xml;*.frx" };
        if (dialog.ShowDialog(this) == true)
        {
            FilePath.Text = dialog.FileName;
            Status.Text = "";
        }
    }

    /// <summary>打开现有模板或从空白页开始设计，点击保存才写入指定文件。</summary>
    private async void Design_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadOrCreateAsync(FilePath.Text);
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
    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var report = new Report();
            await report.LoadAsync(FilePath.Text);
            // 数据集中的 Items 表对应模板数据源 Sales.Items。
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            await report.ShowAsync();
            Status.Text = "预览已关闭。";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    /// <summary>用 Windows 打印对话框选机、设置份数，取消时不提交。</summary>
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            // FastReport.Report 是 ArtsReport.Wpf 包内置的 Windows 打印兼容入口，无需另装包。
            using var report = new FastReport.Report();
            report.Load(FilePath.Text);
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            report.PrintSettings.ShowDialog = true;
            Status.Text = report.Print() ? "已提交到打印队列。" : "已取消打印。";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }

    /// <summary>静默提交一份到默认队列，避免文件型打印机弹出另存窗口。</summary>
    private void SilentPrint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Actions.IsEnabled = false;
            using var printer = LocalPrintServer.GetDefaultPrintQueue();
            if (printer is null || printer.QueuePort?.Name is "PORTPROMPT:" or "FILE:")
            {
                Status.Text = "请先设置默认实体打印机，或使用普通打印。";
                return;
            }

            using var report = new FastReport.Report();
            report.Load(FilePath.Text);
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            report.PrintSettings.Printer = printer.FullName;
            report.PrintSettings.ShowDialog = false;
            Status.Text = report.Print() ? $"已提交到 {printer.FullName}。" : "未提交打印。";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { Actions.IsEnabled = true; }
    }
}

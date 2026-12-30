using ArtsReport.Printing.Core;
using Demo.WinForms.Data;
using Report = ArtsReport.WinForms.Report;

namespace Demo.WinForms.Views;

/// <summary>选择一个本地模板，按需设计、预览或打印。</summary>
public partial class DemoForm : Form
{
    /// <summary>默认选用随程序提供的模板，启动时不访问打印机。</summary>
    public DemoForm()
    {
        InitializeComponent();
        filePath.Text = Path.Combine(AppContext.BaseDirectory, "hello.artsreport.json");
    }

    /// <summary>选取 JSON、XML 或 FRX 模板。取消时保留当前选择。</summary>
    private void SelectFileButton_Click(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择报表文件",
            Filter = "报表文件 (*.json;*.xml;*.frx)|*.json;*.xml;*.frx"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            filePath.Text = dialog.FileName;
            statusLabel.Text = "";
        }
    }

    /// <summary>打开现有模板或从空白页开始设计，点击保存才写入指定文件。</summary>
    private async void DesignButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadOrCreateAsync(filePath.Text);
            using var data = SalesData.Create();
            // 左侧“数据”页可拖放表字段，F5 使用同一数据集预览。
            report.RegisterData(data, "Sales", enableAllTables: true);
            await report.DesignAsync();
            statusLabel.Text = "设计器已关闭。";
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>重新读取模板，让本次预览反映最近一次保存的内容。</summary>
    private async void PreviewButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            // 数据集中的 Items 表对应模板数据源 Sales.Items。
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            await report.ShowAsync();
            statusLabel.Text = "预览已关闭。";
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>让用户选择打印机，取消时不提交作业。</summary>
    private async void PrintButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            using var dialog = new PrintDialog { UseEXDialog = true, AllowPrintToFile = false };
            // 按模板预选打印机，失效的队列不能自动换成其他设备。
            if (report.DefaultPrinterName is { } preferred)
            {
                dialog.PrinterSettings.PrinterName = preferred;
                if (!dialog.PrinterSettings.IsValid)
                {
                    statusLabel.Text = $"找不到报表默认打印机“{preferred}”，请在报表设置中修改或清空。";
                    return;
                }
            }
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            var result = await report.PrintAsync(new PrintOptions
            {
                PrinterName = dialog.PrinterSettings.PrinterName,
                Copies = dialog.PrinterSettings.Copies
            });
            statusLabel.Text = result.Message;
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>跳过选机对话框，指定队列时只向该设备提交，留空使用默认打印机。</summary>
    private async void SilentPrintButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            // 业务代码可以直接指定队列，例如 PrinterName = "收费窗口一"。
            using var data = SalesData.Create();
            report.RegisterData(data, "Sales");
            var result = await report.PrintAsync(new PrintOptions { PrinterName = null });
            statusLabel.Text = result.Message;
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }
}

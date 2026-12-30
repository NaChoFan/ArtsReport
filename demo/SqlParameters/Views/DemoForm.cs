using ArtsReport.Printing.Core;
using Demo.SqlParameters.Data;
using Demo.SqlParameters.ViewModels;
using Report = ArtsReport.WinForms.Report;

namespace Demo.SqlParameters.Views;

/// <summary>在业务窗体中选择订单和筛选条件，设计、预览和两种打印都重新加载同一模板。</summary>
public partial class DemoForm : Form
{
    private readonly OrderParameters _input = new();

    /// <summary>绑定模拟业务输入，默认使用输出目录中的模板副本。启动时不执行查询或打印。</summary>
    public DemoForm()
    {
        InitializeComponent();
        filePath.Text = Path.Combine(AppContext.BaseDirectory, "orders.artsreport.json");
        orderId.DataSource = new[] { 1001, 1002 };
        orderId.DataBindings.Add(nameof(ComboBox.SelectedValue), _input,
            nameof(OrderParameters.OrderId), true, DataSourceUpdateMode.OnPropertyChanged);
        minQuantity.DataBindings.Add(nameof(NumericUpDown.Value), _input,
            nameof(OrderParameters.MinQuantity), true, DataSourceUpdateMode.OnPropertyChanged);
        sampleData.DataBindings.Add(nameof(RadioButton.Checked), _input,
            nameof(OrderParameters.UseSampleData), true, DataSourceUpdateMode.OnPropertyChanged);
    }

    /// <summary>用户选好打印机后，把窗体上的两个值传给报表。取消时不取数、不打印。</summary>
    /// <param name="sender">普通打印按钮。</param>
    /// <param name="e">单击事件数据。</param>
    private async void PrintButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var dialog = new PrintDialog { UseEXDialog = true, AllowPrintToFile = false };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            SalesDatabase.Configure(report);

            // orders.artsreport.json 的 Items 查询条件为 WHERE OrderId = @OrderId AND Quantity >= @MinQuantity
            report.SetParameter("OrderId", _input.OrderId);         // [Parameters.OrderId] → @OrderId
            report.SetParameter("MinQuantity", _input.MinQuantity); // [Parameters.MinQuantity] → @MinQuantity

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

    /// <summary>用模拟数据集或按参数执行的模板查询准备设计。只有在设计器保存时才回写文件。</summary>
    /// <param name="sender">设计按钮。</param>
    /// <param name="e">单击事件数据。</param>
    private async void DesignButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            if (!_input.UseSampleData) SalesDatabase.Configure(report);
            report.SetParameter("OrderId", _input.OrderId);
            report.SetParameter("MinQuantity", _input.MinQuantity);

            // 模拟数据模式不注册数据库驱动，离线也能编辑模板。
            if (!await PrepareDesignerPreviewAsync(report)) return;
            await report.DesignAsync();
            statusLabel.Text = "设计器已关闭。点击预览，按已保存的 SQL 重新查询。";
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>从磁盘读取最新模板，预览窗口准备页面时由报表执行参数化查询。</summary>
    /// <param name="sender">预览按钮。</param>
    /// <param name="e">单击事件数据。</param>
    private async void PreviewButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            SalesDatabase.Configure(report);
            report.SetParameter("OrderId", _input.OrderId);
            report.SetParameter("MinQuantity", _input.MinQuantity);
            await report.ShowAsync();
            statusLabel.Text = "预览已关闭。";
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>仅在明确点击时查询并向默认打印机提交一份，不复用先前预览或设计时的记录。</summary>
    /// <param name="sender">静默打印按钮。</param>
    /// <param name="e">单击事件数据。</param>
    private async void SilentPrintButton_Click(object? sender, EventArgs e)
    {
        try
        {
            actions.Enabled = false;
            using var report = new Report();
            await report.LoadAsync(filePath.Text);
            SalesDatabase.Configure(report);
            report.SetParameter("OrderId", _input.OrderId);
            report.SetParameter("MinQuantity", _input.MinQuantity);
            var result = await report.PrintAsync();
            statusLabel.Text = result.Message;
        }
        catch (Exception ex) { statusLabel.Text = ex.Message; }
        finally { actions.Enabled = true; }
    }

    /// <summary>选择可信的订单模板，取消时保留原文件。选择本身不执行 SQL。</summary>
    /// <param name="sender">选择文件按钮。</param>
    /// <param name="e">单击事件数据。</param>
    private void SelectFileButton_Click(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择可信的订单报表（使用程序目录的 sales.db）",
            Filter = "订单报表 (*.json;*.xml;*.frx)|*.json;*.xml;*.frx"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            filePath.Text = dialog.FileName;
            statusLabel.Text = "";
        }
    }

    /// <summary>只为本次设计提供临时数据。取数失败时允许用户选择无数据设计，不自动换用另一种来源。</summary>
    /// <param name="report">已设置订单号和最少数量的报表。</param>
    /// <returns>预览数据就绪或用户同意无数据设计时返回真，放弃设计时返回假。</returns>
    private async Task<bool> PrepareDesignerPreviewAsync(Report report)
    {
        try
        {
            string preview;
            if (_input.UseSampleData)
            {
                using var data = SampleOrders.Create(_input.OrderId, _input.MinQuantity);
                preview = OrderDesignData.FromDataSet(report, data);
            }
            else
            {
                preview = await SalesDatabase.CreateDesignerDataAsync(report);
            }
            await report.SetDesignerPreviewDataAsync(preview);
            return true;
        }
        catch (Exception ex)
        {
            report.ClearDesignerPreviewData();
            return MessageBox.Show(this, $"{ex.Message}\n\n要在没有预览数据的情况下打开设计器吗？",
                "无法准备设计数据", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }
    }
}

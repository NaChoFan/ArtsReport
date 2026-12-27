using Report = ArtsReport.WinForms.Report;

namespace ArtsReport.WinForms.DesktopAcceptance.Views;

/// <summary>在同一个报表实例上直接调用产品的设计和预览接口，供 WinForms 桌面验收使用。</summary>
internal sealed class AcceptanceForm : Form
{
    private readonly Report _report = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Label _status = new() { Text = "初始：new Report，未加载模板。", Dock = DockStyle.Fill, AutoSize = false };
    private readonly Button _design = new() { Text = "直接打开设计器", AutoSize = true };
    private readonly Button _preview = new() { Text = "预览同一报表", AutoSize = true };

    /// <summary>创建验收窗体并绑定设计和预览按钮。</summary>
    internal AcceptanceForm()
    {
        Text = "ArtsReport 产品DLL桌面验收"; Width = 760; Height = 240;
        FlowLayoutPanel actions = new() { Dock = DockStyle.Top, AutoSize = true };
        actions.Controls.AddRange([_design, _preview]); Controls.Add(_status); Controls.Add(actions);
        _design.Click += async (_, _) => await ExecuteAsync(async () =>
        {
            await _report.DesignAsync(_closing.Token);
            try
            {
                var document = _report.Document;
                _status.Text = $"设计结束：{document.Name}；页数 {document.Pages.Count}；组件数 {document.Pages.Sum(p => p.Bands.Sum(b => b.Components.Count))}。文件：{_report.FileName ?? "尚未保存"}";
            }
            catch (InvalidOperationException) { _status.Text = "设计已取消：当前Report仍未加载模板。"; }
        });
        _preview.Click += async (_, _) => await ExecuteAsync(async () =>
        {
            await _report.ShowAsync(_closing.Token);
            _status.Text = "预览正常关闭；仍为同一产品Report。";
        });
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        _design.Enabled = false; _preview.Enabled = false;
        try { await action(); }
        catch (Exception error) { _status.Text = $"失败：{error.GetType().Name}：{error.Message}"; }
        finally { if (!IsDisposed) { _design.Enabled = true; _preview.Enabled = true; } }
    }

    /// <inheritdoc />
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closing.Cancel(); _report.Dispose(); _closing.Dispose(); base.OnFormClosed(e);
    }
}

using System.Windows;
using ArtsReport.Wpf.Preview;
using Microsoft.Win32;

namespace ArtsReport.Wpf.Views;

/// <summary>承载原生分页预览。数据重排、提交和取消由每个窗口独立的视图模型负责。</summary>
internal partial class PreviewWindow : Window
{
    private bool _closed;

    /// <summary>绑定已完成首次渲染的窗口模型，不调用打印机。</summary>
    /// <param name="model">当前报表会话持有的模型。</param>
    internal PreviewWindow(PreviewModel model)
    {
        InitializeComponent();
        model.SelectExportPath = SelectExportPath;
        model.ConfirmHostPrint = ConfirmHostPrint;
        DataContext = model;
    }

    /// <summary>仅在用户点击导出后打开本机对话框，确认替换由系统负责，文件写入交给当前预览命令。</summary>
    /// <param name="extension">已选择格式对应的不带点扩展名。</param>
    /// <returns>用户确认的本地路径，取消时为空。</returns>
    private string? SelectExportPath(string extension)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出当前预览",
            FileName = DataContext is PreviewModel { IsContinuation: true } ? "断打新增记录" : "报表",
            DefaultExt = "." + extension,
            Filter = $"{extension.ToUpperInvariant()} 文件 (*.{extension})|*.{extension}",
            AddExtension = true,
            OverwritePrompt = true,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    /// <summary>通过宿主服务提交前明确提示打印范围，回车和关闭对话框均不默认提交。</summary>
    /// <param name="message">当前整单或断打作业的页数和提交方式。</param>
    /// <returns>用户明确选择“是”时返回真。</returns>
    private bool ConfirmHostPrint(string message) =>
        MessageBox.Show(this, message, "确认打印", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            == MessageBoxResult.Yes;

    /// <summary>关闭时立即取消重排并解除对位图的绑定。窗口服务随后等待后台操作结束。</summary>
    /// <param name="e">窗口关闭事件。</param>
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        (DataContext as PreviewModel)?.Close();
        DataContext = null;
        base.OnClosed(e);
    }

    /// <summary>允许调用线程取消模态窗口，避免跨线程访问控件。</summary>
    internal void RequestCancellation()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(new Action(() => { if (!_closed) Close(); }));
    }
}

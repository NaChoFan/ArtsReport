using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArtsReport.Wpf.Preview;
using Microsoft.Win32;

namespace ArtsReport.Wpf.Views;

/// <summary>承载原生分页预览。数据重排、提交和取消由每个窗口独立的视图模型负责。</summary>
internal partial class PreviewWindow : Window
{
    private bool _closed;

    /// <summary>先绑定窗口和交互，首屏由窗口服务在首次绘制后启动。</summary>
    /// <param name="model">当前报表会话持有的模型。</param>
    internal PreviewWindow(PreviewModel model)
    {
        InitializeComponent();
        Icon ??= WindowIconProvider.DefaultIcon;
        model.SelectExportPath = SelectExportPath;
        model.ConfirmHostPrint = ConfirmHostPrint;
        DataContext = model;
    }

    /// <summary>和标题栏关闭共用取消路径，窗口服务将等待准备与渲染退出。</summary>
    private void CancelLoadingClick(object sender, RoutedEventArgs e) => Close();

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

    /// <summary>按当前预览视口宽度自动计算适应页宽的缩放比例。</summary>
    /// <param name="sender">触发点击的按钮。</param>
    /// <param name="e">路由事件参数。</param>
    private void FitWidthClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PreviewModel { SelectedPage.Image: { } image } model) return;
        double available = PreviewScrollViewer.ViewportWidth - 56;
        if (available <= 0) available = ActualWidth - 80;
        if (image.Width <= 0 || available <= 0) return;
        model.SetZoomPercent(available / image.Width * 100.0);
    }

    /// <summary>按住 Ctrl 滚动滚轮时以 10% 步进缩放纸张，避免误触滚动条。</summary>
    /// <param name="sender">窗口对象。</param>
    /// <param name="e">鼠标滚轮事件参数。</param>
    private void WindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control) return;
        if (DataContext is not PreviewModel model) return;
        model.SetZoomPercent(model.ZoomPercent + (e.Delta > 0 ? 10 : -10));
        e.Handled = true;
    }

    /// <summary>支持 PageUp/PageDown 翻页与 Ctrl+0/+/- 缩放快捷键，输入控件聚焦时不拦截。</summary>
    /// <param name="sender">窗口对象。</param>
    /// <param name="e">键盘事件参数。</param>
    private void WindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not PreviewModel model) return;
        if (Keyboard.FocusedElement is TextBoxBase or ComboBox or ComboBoxItem) return;

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        if (!ctrl)
        {
            if (e.Key == Key.PageUp && model.PreviousPageCommand.CanExecute(null))
            {
                model.PreviousPageCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.PageDown && model.NextPageCommand.CanExecute(null))
            {
                model.NextPageCommand.Execute(null);
                e.Handled = true;
            }
            return;
        }

        if (e.Key is Key.D0 or Key.NumPad0)
        {
            model.SetZoomPercent(100);
            e.Handled = true;
        }
        else if (e.Key is Key.OemPlus or Key.Add && model.ZoomInCommand.CanExecute(null))
        {
            model.ZoomInCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key is Key.OemMinus or Key.Subtract && model.ZoomOutCommand.CanExecute(null))
        {
            model.ZoomOutCommand.Execute(null);
            e.Handled = true;
        }
    }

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

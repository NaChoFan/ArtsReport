using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using ArtsReport.Avalonia.Preview;

namespace ArtsReport.Avalonia.Views;

/// <summary>预览视图只承载声明式布局、文件位置选择和用户确认，报表操作由预览模型串行执行。</summary>
internal partial class PreviewWindow : Window
{
    private readonly ScrollViewer? _scrollViewer;

    /// <summary>加载视图并挂载快捷键与滚轮缩放。未设置模型时不读取模板、业务数据或打印机。</summary>
    public PreviewWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Icon ??= WindowIconProvider.DefaultIcon;
        _scrollViewer = this.FindControl<ScrollViewer>("PreviewScrollViewer");
        AddHandler(PointerWheelChangedEvent, OnPreviewPointerWheelChanged, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>和标题栏关闭共用取消路径，窗口服务将等待准备与渲染退出。</summary>
    private void CancelLoadingClick(object? sender, RoutedEventArgs e) => Close();

    /// <summary>弹出本地保存对话框，不提前创建或修改目标文件。</summary>
    /// <param name="extension">当前导出格式的小写扩展名，不含点号。</param>
    /// <returns>用户确认的本地路径，取消时返回空。</returns>
    /// <exception cref="InvalidOperationException">目标不支持本地原子写入。</exception>
    internal async Task<string?> SelectExportPathAsync(string extension)
    {
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出当前预览",
            SuggestedFileName = $"report.{extension}",
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new($"{extension.ToUpperInvariant()} 文件") { Patterns = [$"*.{extension}"] }],
        });
        if (file is null) return null;
        return file.TryGetLocalPath() ?? throw new InvalidOperationException("请选择本地文件系统中的输出路径。");
    }

    /// <summary>在当前预览上方显示打印范围。关闭或取消确认框均不提交打印。</summary>
    /// <param name="message">包含整单或断打范围及页数的确认文字。</param>
    /// <returns>仅用户明确点击确认时返回真。</returns>
    internal Task<bool> ConfirmPrintAsync(string message) =>
        new PrintConfirmation { DataContext = message }.ShowDialog<bool>(this);

    /// <summary>显示已查得的队列，用户取消或关闭窗口均不提交。</summary>
    /// <param name="selection">本次选机草稿，包含输出范围和可用设备。</param>
    /// <returns>仅用户明确确认有效选择时为真。</returns>
    internal Task<bool> SelectPrinterAsync(PrinterSelection selection) =>
        new PrinterSelectionWindow { DataContext = selection }.ShowDialog<bool>(this);

    /// <summary>根据当前滚动视口宽度自动计算适应页宽的缩放比例。</summary>
    /// <param name="sender">触发点击的按钮。</param>
    /// <param name="e">路由事件参数。</param>
    private void FitWidthClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PreviewModel { SelectedPage.Image: { } image } model) return;
        double available = (_scrollViewer?.Viewport.Width ?? Bounds.Width) - 56;
        if (image.Size.Width <= 0 || available <= 0) return;
        model.SetZoomPercent(available / image.Size.Width * 100.0);
    }

    /// <summary>按住 Ctrl 滚动滚轮时以 10% 步进缩放纸张。</summary>
    /// <param name="sender">触发事件的窗口。</param>
    /// <param name="e">指针滚轮事件参数。</param>
    private void OnPreviewPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (DataContext is not PreviewModel model) return;
        model.SetZoomPercent(model.ZoomPercent + (e.Delta.Y > 0 ? 10 : -10));
        e.Handled = true;
    }

    /// <summary>支持 PageUp/PageDown 翻页及 Ctrl+0/+/- 缩放快捷键，输入控件聚焦时不拦截。</summary>
    /// <param name="sender">触发事件的窗口。</param>
    /// <param name="e">按键事件参数。</param>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not PreviewModel model) return;
        if (FocusManager?.GetFocusedElement() is TextBox or ComboBox or ComboBoxItem) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!ctrl)
        {
            if (e.Key == Key.PageUp && model.CanPreviousPage)
            {
                model.PreviousPage();
                e.Handled = true;
            }
            else if (e.Key == Key.PageDown && model.CanNextPage)
            {
                model.NextPage();
                e.Handled = true;
            }
            return;
        }

        if (e.Key is Key.D0 or Key.NumPad0)
        {
            model.ResetZoom();
            e.Handled = true;
        }
        else if (e.Key is Key.OemPlus or Key.Add && model.CanZoomIn)
        {
            model.ZoomIn();
            e.Handled = true;
        }
        else if (e.Key is Key.OemMinus or Key.Subtract && model.CanZoomOut)
        {
            model.ZoomOut();
            e.Handled = true;
        }
    }
}

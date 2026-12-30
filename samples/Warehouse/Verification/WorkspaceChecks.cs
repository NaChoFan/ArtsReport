using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Demo.Warehouse.Services;
using Demo.Warehouse.ViewModels;
using Demo.Warehouse.Views;

namespace Demo.Warehouse.Verification;

/// <summary>在隔离库中验证工作台筛选和录单，渲染实际视图供人工检查。</summary>
internal static class WorkspaceChecks
{
    /// <summary>加载三个窗口的布局和数据绑定，不显示窗口、不枚举打印机。</summary>
    /// <param name="directory">业务检查已经初始化的本次验收目录。</param>
    public static void Run(string directory)
    {
        var session = new WarehouseSession(directory);
        var window = new MainWindow();
        var dialogs = new WorkspaceDialogs(window);
        var workspace = new WorkspaceViewModel(session, dialogs);
        if (workspace.SourceIndex != 1)
            throw new InvalidDataException("重开已保存的连接后没有恢复按单号取数。");
        workspace.SourceIndex = 0;
        window.DataContext = workspace;
        Capture(window, directory, "workspace", 1360, 822);
        workspace.Filter = 2;
        if (workspace.Selected is not { IsInbound: false } issue || window.SilentButton.IsEnabled
            || !window.PrintButton.IsEnabled || !Equals(window.PrintButton.CommandParameter, "Print")
            || !Equals(window.RehearseButton.CommandParameter, "Rehearse"))
            throw new InvalidDataException("工作台选单或普通打印、演练和静默打印的绑定异常。");
        // 只验证按钮状态，绝不通过测试按钮向真实打印机提交任务。
        workspace.SetPrinters(["仓库 A4", "Microsoft Print to PDF"]);
        workspace.PrinterName = "仓库 A4";
        if (!window.SilentButton.IsEnabled) throw new InvalidDataException("指定实体队列后未启用静默打印。");
        workspace.SetPrinters(["Microsoft Print to PDF"]);
        if (workspace.PrinterName is not null || window.SilentButton.IsEnabled)
            throw new InvalidDataException("刷新后原队列消失时必须清空选择并禁用静默打印。");
        workspace.PrinterName = "Microsoft Print to PDF";
        if (window.SilentButton.IsEnabled || !window.PrintButton.IsEnabled || !workspace.PrinterHint.Contains("保存位置"))
            throw new InvalidDataException("PDF 虚拟打印机应提示保存，并且只能使用交互式打印。");
        workspace.Search = issue.Number;
        workspace.SourceIndex = 1;
        if (workspace.Documents.Count != 1 || workspace.Selected?.Number != issue.Number)
            throw new InvalidDataException("按单号过滤结果不正确。");
        Capture(window, directory, "issue-workspace", 1104, 680);
        var entry = new EntryViewModel(session.Store, true) { Partner = "青禾采购演示供应商", Remark = "二号库区收货" };
        entry.AddCommand.Execute(null);
        entry.AddCommand.Execute(null);
        entry.Rows[0].Quantity = "15";
        entry.Rows[1].Price = "12.50";
        Capture(new EntryWindow { DataContext = entry }, directory, "entry", 880, 602);
        var settings = new ConnectionViewModel(session, dialogs);
        settings.TestCommand.Execute(null);
        if (!settings.Message.StartsWith("连接成功", StringComparison.Ordinal))
            throw new InvalidDataException(settings.Message);
        Capture(new ConnectionWindow { DataContext = settings }, directory, "connection", 640, 411);
    }

    /// <summary>在指定客户区尺寸下执行 WPF 布局并写出本次数据的窗口截图。</summary>
    /// <param name="window">绑定完成的视图。</param>
    /// <param name="directory">验收目录。</param>
    /// <param name="name">截图文件名，不含扩展名。</param>
    /// <param name="width">客户区宽度，单位为设备无关像素。</param>
    /// <param name="height">客户区高度，单位为设备无关像素。</param>
    private static void Capture(Window window, string directory, string name, int width, int height)
    {
        var view = (FrameworkElement)window.Content;
        var bounds = new Rect(0, 0, width, height);
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (var context = backdrop.RenderOpen()) context.DrawRectangle(window.Background, null, bounds);
        image.Render(backdrop);
        // DataGrid 首帧确定可用区域，列宽计算与绑定在渲染队列中异步完成。
        foreach (int passWidth in new[] { width - 48, width })
        {
            var frame = new Rect(0, 0, passWidth, height);
            view.Measure(frame.Size);
            view.Arrange(frame);
            view.UpdateLayout();
            image.Render(view);
            view.Dispatcher.Invoke(() => view.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        }
        image.Clear();
        image.Render(backdrop);
        image.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(file);
    }
}

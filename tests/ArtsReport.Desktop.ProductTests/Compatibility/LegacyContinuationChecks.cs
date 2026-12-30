using ArtsReport.Desktop.ProductTests.Printing;
using System.Data;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using ArtsReport.Wpf.Preview;
using ProductReport = ArtsReport.Wpf.Report;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>在已有 STA 上离线验证断打，检查预览像素及打印矢量图形，以内存接收器代替系统打印队列。</summary>
internal static class LegacyContinuationChecks
{
    private const string Template = """
        <Report>
          <Dictionary>
            <TableDataSource Name="Entries" ReferenceName="ds.Items" Enabled="true">
              <Column Name="Label" DataType="System.String"/>
            </TableDataSource>
          </Dictionary>
          <ReportPage Name="Paper" PaperWidth="50.8" PaperHeight="76.2" LeftMargin="0" RightMargin="0" TopMargin="0" BottomMargin="0">
            <DataBand Name="Rows" Height="18.9" Width="180" DataSource="Entries">
              <TextObject Name="Marker" Fill="#FF0000" Width="12" Height="12"/>
              <TextObject Name="Value" Left="20" Width="110" Height="18" Text="[Entries.Label]"/>
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>使用四行合成数据依次验证旧入口、窗口命令、取消和刷新，不创建可见窗口或访问设备。</summary>
    internal static void Run()
    {
        using DataSet data = new();
        var table = data.Tables.Add("Items");
        table.Columns.Add("Label", typeof(string));
        foreach (string label in new[] { "A", "B", "C", "D" }) table.Rows.Add(label);
        string path = Path.Combine(AppContext.BaseDirectory, $"continuation-{Guid.NewGuid():N}.frx");
        try
        {
            File.WriteAllText(path, Template);
            CheckDirect(path, data);
            ModalDispatcher.Run(() => CheckPreviewAsync(path, data));
            ModalDispatcher.Run(() => CheckHostPrintAsync(path, data));
        }
        finally { File.Delete(path); }
    }

    /// <summary>直接断打和随后的普通打印分别使用指定位置和原始位置，取消对话框不提交。</summary>
    /// <param name="path">只含测试数据的模板文件。</param>
    /// <param name="data">宿主持有的内存表。</param>
    private static void CheckDirect(string path, DataSet data)
    {
        using Report report = new();
        report.Load(path);
        report.RegisterData(data, "ds");
        int calls = 0;
        report.PrintSettings.Submit = (_, prompt, pages, _) =>
        {
            Check(prompt, "断打改变了对话框设置。");
            pages.VerifySubmission();
            CheckPrintMarker(pages, ++calls == 1 ? 17 : 0);
            return new PrintResult(true, "模拟已提交。");
        };
        PrintContinuation settings = new() { SkipRows = 2, StartRow = 3, TopMillimeters = 5, RowHeightMillimeters = 6 };
        Check(report.PrintContinuation(settings) && report.Print() && calls == 2, "断打没有独立提交或恢复普通打印。");
        report.PrintSettings.Submit = (_, _, _, _) => null;
        Check(!report.PrintContinuation(settings), "取消打印对话框被报告为提交成功。");
    }

    /// <summary>通过绑定命令验证纸面行号、实际位置、切回整单和取消。接收器同时检查页面引用和实际像素。</summary>
    /// <param name="path">测试模板路径。</param>
    /// <param name="data">注册的四行数据。</param>
    /// <returns>完成所有窗口操作后的任务。</returns>
    private static async Task CheckPreviewAsync(string path, DataSet data)
    {
        using ProductReport report = new();
        await report.LoadAsync(path);
        report.RegisterData(data, "ds", true);
        var full = await report.PrepareAsync();
        ReportLayoutDocument? submitted = null;
        int calls = 0;
        PrintSettings settings = new()
        {
            Submit = (_, _, pages, _) =>
            {
                pages.VerifySubmission();
                CheckPrintMarker(pages, 17);
                calls++;
                return new PrintResult(true, "模拟已提交。");
            },
        };
        using PreviewModel model = new(report, layout =>
        {
            submitted = layout;
            return settings.PrintAsync(report, layout);
        }, "打印", default);
        await model.ReplaceAsync(full, default);
        Check(report.Windows is ArtsReport.Wpf.Services.ReportWindowService { UseWindowsPrintDialog: true }
            && model.CanContinue && model.CanPrint, "默认 WPF 预览未启用打印和断打。");
        await ArtsReport.Desktop.ProductTests.Preview.PreviewPageCacheChecks.RunAsync(path, data);
        await CheckToolbarAsync(report, full);
        await CheckWithoutPrinterAsync(report, full);
        Check(model.ExportFormats.SequenceEqual(Enum.GetValues<RenderFormat>()) && model.ExportSettings.Format == RenderFormat.Pdf,
            "预览导出格式不完整或默认格式错误。");
        model.SelectExportPath = _ => null;
        await ExecuteAsync(model, model.ExportCommand);
        Check(model.Status == "已取消导出。" && ReferenceEquals(full, model.CurrentLayout), "取消选址改变了整单。");
        model.EditCommand.Execute(null);
        var draft = model.Draft ?? throw new InvalidOperationException("未打开断打设置。");
        draft.PrintedRows = "2";
        draft.StartRow = "3";
        draft.RowHeight = "6";
        draft.FirstRowTop = "5";
        Check(!model.PrintCommand.CanExecute(null) && !model.ExportCommand.CanExecute(null), "编辑时允许输出旧整单。");
        await ExecuteAsync(model, model.ApplyCommand);
        Check(model.IsContinuation && !model.IsEditing, "按行定位未完成。" + model.Status);
        var preview = model.CurrentLayout!;
        var rows = preview.Pages.SelectMany(page => page.Bands).Where(band => band.Kind == ReportBandKind.Data).ToArray();
        var labels = rows.SelectMany(row => row.Components).Where(item => item.SourceName == "Value")
            .Select(item => ((TextLayoutContent)item.Content!).Text);
        Check(labels.SequenceEqual(["C", "D"]) && Math.Abs(rows[0].Bounds.Top - 17) < .001, "记录过滤或实际行号错误。");
        CheckMarker((BitmapSource)model.SelectedPage!.Image!, 17);
        Check(calls == 0 && ReferenceEquals(report.PreparedPages, full), "预览期间触发了打印或覆盖原始准备页。");
        await CheckExportAsync(model, ["C", "D"]);
        await ExecuteAsync(model, model.PrintCommand);
        Check(calls == 1 && ReferenceEquals(preview, submitted), "预览与提交的布局不一致。" + model.Status);

        model.EditCommand.Execute(null);
        model.Draft!.StartRow = "0";
        await ExecuteAsync(model, model.ApplyCommand);
        Check(model.IsEditing && !model.PrintCommand.CanExecute(null), "起始行 0 未被拒绝。");
        model.CancelCommand.Execute(null);
        Check(!model.IsEditing && ReferenceEquals(preview, model.CurrentLayout), "取消设置丢失原断打布局。");
        await ExecuteAsync(model, model.RestoreCommand);
        Check(!model.IsContinuation && ReferenceEquals(full, model.CurrentLayout), "恢复整单重复取数或保留断打参数。");
        CheckMarker((BitmapSource)model.SelectedPage!.Image!, 0);
        await CheckExportAsync(model, ["A", "B", "C", "D"]);

        model.EditCommand.Execute(null);
        var distance = model.Draft!;
        distance.PositionMode = 1;
        distance.StartTop = "14.5";
        distance.PrintedRows = "0";
        distance.StartRow = "无效但未启用";
        await ExecuteAsync(model, model.ApplyCommand);
        Check(model.IsContinuation && model.CurrentLayout!.Pages.Single().Bands.Count(b => b.Kind == ReportBandKind.Data) == 4,
            "按毫米定位时误跳过了新增记录。" + model.Status);
        CheckMarker((BitmapSource)model.SelectedPage!.Image!, 14.5);
        model.EditCommand.Execute(null);
        model.Draft!.PrintedRows = "4";
        await ExecuteAsync(model, model.ApplyCommand);
        Check(model.IsEditing && !model.PrintCommand.CanExecute(null) && calls == 1, "无新增行时允许提交旧布局。");
        model.CancelCommand.Execute(null);
        await model.ReplaceAsync(await report.RefreshAsync(), default);
        Check(!model.IsContinuation && !model.IsEditing && ReferenceEquals(model.CurrentLayout, report.PreparedPages),
            "外部刷新后仍残留上次断打。");

        model.EditCommand.Execute(null);
        model.Draft!.StartRow = "2";
        model.ApplyCommand.Execute(null);
        model.CancelCommand.Execute(null);
        await model.PendingOperation;
        Check(!model.IsEditing && !model.IsContinuation && calls == 1, "取消重排后仍发布迟到结果。");
        model.EditCommand.Execute(null);
        model.Draft!.StartRow = "3";
        model.ApplyCommand.Execute(null);
        model.Close();
        await model.PendingOperation;
        Check(model.CurrentLayout is null && model.Pages.Count == 0 && !model.PrintCommand.CanExecute(null)
            && !model.ExportCommand.CanExecute(null),
            "关窗后仍保留布局或允许提交。");
    }

    /// <summary>窗口无系统打印入口且报表没有注入设备服务时，仍可通过行号重排并导出新增记录。</summary>
    /// <param name="report">只使用合成数据且未注入打印服务的报表。</param>
    /// <param name="full">本次测试的整单布局。</param>
    /// <returns>完成断打预览及真实 JSON 导出的任务。</returns>
    private static async Task CheckWithoutPrinterAsync(ProductReport report, ReportLayoutDocument full)
    {
        using PreviewModel model = new(report, null, "打印", default);
        await model.ReplaceAsync(full, default);
        Check(!model.CanPrint && model.CanContinue, "未提供设备时不应阻止断打预览。");
        model.EditCommand.Execute(null);
        var draft = model.Draft ?? throw new InvalidOperationException("无设备预览未打开断打设置。");
        draft.StartRow = "2";
        draft.PrintedRows = "3";
        await ExecuteAsync(model, model.ApplyCommand);
        Check(model.IsContinuation && !model.PrintCommand.CanExecute(null), "断打意外启用设备提交。" + model.Status);
        await CheckExportAsync(model, ["D"]);
        Check(ReferenceEquals(report.PreparedPages, full), "无设备的断打导出覆盖了整单。");
    }

    /// <summary>模拟用户选择新文件，回读真实导出的数据，核对整单与断打分别使用当前已预览的批次。</summary>
    /// <param name="model">已完成排版的窗口模型。</param>
    /// <param name="expected">当前布局可见的明细文本，按物理页顺序排列。</param>
    /// <returns>导出命令和回读检查全部完成的任务。</returns>
    internal static async Task CheckExportAsync(PreviewModel model, string[] expected)
    {
        string path = Path.Combine(AppContext.BaseDirectory, $"preview-{Guid.NewGuid():N}.json");
        try
        {
            model.ExportSettings.Format = RenderFormat.Json;
            model.SelectExportPath = extension => extension == "json" ? path : null;
            await ExecuteAsync(model, model.ExportCommand);
            Check(File.Exists(path), "未输出预览文件。" + model.Status);
            using JsonDocument result = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
            var labels = result.RootElement.GetProperty("pages").EnumerateArray()
                .SelectMany(page => page.GetProperty("bands").EnumerateArray())
                .SelectMany(band => band.GetProperty("components").EnumerateArray())
                .Where(item => item.GetProperty("name").GetString() == "Value")
                .Select(item => item.GetProperty("text").GetString());
            Check(labels.SequenceEqual(expected), "导出使用了其它布局。");
        }
        finally { File.Delete(path); }
    }

    /// <summary>注入服务时必须先让用户确认。宿主拒绝打印后保留拒绝结果，不自动重试或回退系统队列。</summary>
    /// <param name="path">仅含合成记录的测试模板。</param>
    /// <param name="data">本次测试的内存表。</param>
    /// <returns>取消与拒绝两次模拟打印检查完成的任务。</returns>
    private static async Task CheckHostPrintAsync(string path, DataSet data)
    {
        var printer = new PreviewPrinterProbe();
        using ProductReport report = new(printer);
        await report.LoadAsync(path);
        report.RegisterData(data, "ds", true);
        using PreviewModel model = new(report, null, "打印", default);
        await model.ReplaceAsync(await report.PrepareAsync(), default);
        Check(report.Windows is ArtsReport.Wpf.Services.ReportWindowService { UseWindowsPrintDialog: false }
            && !model.CanPrint, "未授权的打印入口可用。");
        model.ConfirmHostPrint = _ => false;
        await ExecuteAsync(model, model.PrintCommand);
        Check(printer.Calls == 0 && model.Status == "已取消打印。", "未确认就调用了宿主打印服务。");
        model.ConfirmHostPrint = prompt => prompt.Contains("整单", StringComparison.Ordinal)
            && prompt.Contains("1 份", StringComparison.Ordinal) && prompt.Contains("打印机", StringComparison.Ordinal);
        await ExecuteAsync(model, model.PrintCommand);
        Check(printer.Calls == 1 && model.Status.Contains("模拟拒绝", StringComparison.Ordinal),
            "未尊重宿主提交回执。" + model.Status);
    }

    /// <summary>加载业务窗口的真实 XAML，检查导出、打印和断打绑定，不显示窗口或打开系统对话框。</summary>
    /// <param name="report">已准备整单的产品报表。</param>
    /// <param name="full">与窗口配对的整单布局。</param>
    /// <returns>控件完成首次数据绑定的任务。</returns>
    private static async Task CheckToolbarAsync(ProductReport report, ReportLayoutDocument full)
    {
        using PreviewModel model = new(report, _ => throw new InvalidOperationException("初始绑定不允许提交打印。"), "打印", default);
        await model.ReplaceAsync(full, default);
        var window = new ArtsReport.Wpf.Views.PreviewWindow(model);
        try
        {
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            Check(window.ExportFormatBox.Items.Count == model.ExportFormats.Count
                && window.ExportFormatBox.SelectedItem is RenderFormat.Pdf, "导出格式未绑定到当前窗口。");
            Check(window.ExportButton.Command == model.ExportCommand && window.ExportButton.IsEnabled
                && window.PrintButton.Command == model.PrintCommand && window.PrintButton.IsEnabled
                && window.ContinuationButton.Command == model.EditCommand && window.ContinuationButton.IsEnabled,
                "业务预览工具栏缺少可执行的导出、打印或断打操作。");
            Check(window.RestoreButton.Visibility == Visibility.Collapsed, "整单状态提前显示了恢复入口。");
            Check(window.Icon is not null, "预览窗体缺少默认图标。");
            Check(model.SelectedPage?.ToString() == "第 1 页", "页码项 ToString 暴露了默认记录调试文本。");
            Check(window.PageSelectorBox.Items.Count == model.Pages.Count, "页码下拉框未正确绑定页面集合。");
            Check(Math.Abs(model.ZoomPercent - 100) < 0.01 && model.ZoomText == "100%", "默认缩放比例应为 100%。");
            model.ZoomInCommand.Execute(null);
            Check(model.ZoomPercent == 125, "放大按钮未按预设档位切换至 125%。");
            model.ZoomOutCommand.Execute(null);
            Check(model.ZoomPercent == 100, "缩小按钮未按预设档位返回 100%。");
            model.SetZoomPercent(999);
            Check(model.ZoomPercent == 400, "缩放上限未钳制在 400%。");
            model.SetZoomPercent(1);
            Check(model.ZoomPercent == 25, "缩放下限未钳制在 25%。");
            model.ResetZoomCommand.Execute(null);
            Check(model.ZoomPercent == 100, "重置缩放未恢复 100%。");
            if (model.Pages.Count > 1)
            {
                Check(!model.PreviousPageCommand.CanExecute(null) && model.NextPageCommand.CanExecute(null),
                    "首页翻页命令可用性不正确。");
                model.NextPageCommand.Execute(null);
                Check(model.CurrentPageIndex == 1 && model.PreviousPageCommand.CanExecute(null),
                    "下一页命令未正确切换页码。");
                model.PreviousPageCommand.Execute(null);
                Check(model.CurrentPageIndex == 0, "上一页命令未正确返回首页。");
            }
        }
        finally { window.Close(); }
    }

    /// <summary>按实际按钮的可用性触发命令，等待该命令的异步工作结束。</summary>
    /// <param name="model">当前窗口的状态。</param>
    /// <param name="command">待触发的操作。</param>
    /// <returns>窗口本次操作任务。</returns>
    private static Task ExecuteAsync(PreviewModel model, PreviewCommand command)
    {
        Check(command.CanExecute(null), "预期操作被禁用。" + model.Status);
        command.Execute(null);
        return model.PendingOperation;
    }

    /// <summary>检查明细起点在打印图形树中的真实位置，断打时上方区域不允许有其它有色图形。</summary>
    /// <param name="pages">实际打印使用的固定布局分页器。</param>
    /// <param name="expected">明细标记距纸顶的毫米数。</param>
    private static void CheckPrintMarker(DocumentPaginator pages, double expected)
    {
        using var page = pages.GetPage(0);
        var graphics = PrintPageDrawings.Read(page).ToArray();
        Check(graphics.All(item => item.Item is not ImageDrawing), "断打文字和明细背景被转成了位图。");
        var ink = graphics.Where(item => item.Item is GeometryDrawing { Brush: SolidColorBrush brush }
            && brush.Color != Colors.White).ToArray();
        double top = ink.Where(item => item.Item is GeometryDrawing { Brush: SolidColorBrush brush }
            && brush.Color == Colors.Red).Min(item => item.Bounds.Top);
        double millimeters = top * 25.4 / 96;
        Check(Math.Abs(expected - millimeters) < .02, $"断打预期起点为 {expected} 毫米，实际为 {millimeters} 毫米。");
        Check(ink.All(item => item.Bounds.Top >= expected * 96 / 25.4 - .01), "断打起点以上存在有色图形。");
    }

    /// <summary>独立按页面高度换算毫米位置，逐行检查首个红色像素，不依赖布局声明。</summary>
    /// <param name="image">预览实际生成的图像。</param>
    /// <param name="expected">红色明细起点距纸顶的毫米数。</param>
    private static void CheckMarker(BitmapSource image, double expected)
    {
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        byte[] column = new byte[4 * image.PixelHeight];
        bitmap.CopyPixels(new Int32Rect(4, 0, 1, image.PixelHeight), column, 4, 0);
        int row = 0;
        while (row < image.PixelHeight && !(column[4 * row + 2] > 200 && column[4 * row + 1] < 80)) row++;
        double actual = row * 76.2 / image.PixelHeight;
        Check(Math.Abs(expected - actual) < .5, $"预期起点为 {expected} 毫米，实际为 {actual} 毫米。");
        int reserved = (int)Math.Floor(expected * image.PixelHeight / 76.2);
        if (reserved == 0) return;
        int stride = image.PixelWidth * 4;
        byte[] pixels = new byte[reserved * stride];
        bitmap.CopyPixels(new Int32Rect(0, 0, image.PixelWidth, reserved), pixels, stride, 0);
        Check(pixels.All(value => value == 255), "断打起点以上存在非白像素。");
    }

    /// <summary>验证失败时保留可定位的场景信息。</summary>
    /// <param name="condition">需要成立的状态约束。</param>
    /// <param name="message">验证失败时的提示。</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

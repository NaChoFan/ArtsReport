using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastReport;
using FastReport.Printing;
using ArtsReport.Desktop.ProductTests.Printing;
using ArtsReport.Printing.Core;
using SkiaSharp;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>以本地回执替代 Windows 队列，验证同步打印调用和真实打印页绘制，不访问打印机。</summary>
internal static class LegacyPrintingChecks
{
    /// <summary>在 STA 上使用独立的两页模板，覆盖直接打印、对话框取消和异常传播。</summary>
    internal static void Run()
    {
        const string template = """
            <Report PrintSettings.Printer="报表队列" PrintSettings.SavePrinterWithReport="true">
              <ReportPage Name="First" PaperWidth="25.4" PaperHeight="50.8" LeftMargin="0" RightMargin="0" TopMargin="0" BottomMargin="0">
                <ReportTitleBand Name="Title" Height="32">
                  <TextObject Name="PrintOnly" Width="32" Height="32" Fill="#FF0000" Text="8" TextFill="#008000" Exportable="false"/>
                  <TextObject Name="NoPrint" Left="48" Width="32" Height="32" Fill="#0000FF" Printable="false"/>
                </ReportTitleBand>
              </ReportPage>
              <ReportPage Name="Second" PaperWidth="50.8" PaperHeight="50.8" LeftMargin="0" RightMargin="0" TopMargin="0" BottomMargin="0">
                <ReportTitleBand Name="Other" Height="32">
                  <PictureObject Name="Logo" Left="8" Top="4" Width="16" Height="16" Image="iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAGUlEQVR4AQEOAPH/AP8AAAD/AAAAAP//yAAegQTFLovbIAAAAABJRU5ErkJggg=="/>
                </ReportTitleBand>
              </ReportPage>
            </Report>
            """;
        string file = Path.Combine(AppContext.BaseDirectory, $"print-{Guid.NewGuid():N}.frx");
        try
        {
            File.WriteAllText(file, template);
            using var report = new Report();
            var settings = report.PrintSettings;
            int calls = 0;
            settings.Submit = (options, prompt, pages, _) =>
            {
                calls++;
                if (prompt || options.PrinterName != "离线测试队列" || options.Copies != 3)
                    throw new InvalidOperationException("打印没有传递指定队列、份数或静默设置。");
                pages.VerifySubmission();
                CheckPages(pages);
                return new PrintResult(true, "测试接收器已读取页面。");
            };
            report.Load(file);
            settings.Printer = "离线测试队列";
            settings.Copies = 3;
            settings.ShowDialog = false;
            // 旧调用方直接 Print，必须先隐式准备，再单次提交全部页面与份数。
            if (!report.Print() || calls != 1) throw new InvalidOperationException("直接打印未按一次作业提交。");

            settings.Copies = 0;
            ExpectFailure(report, "份数");
            if (calls != 1) throw new InvalidOperationException("非法份数仍提交到了队列。");
            settings.Copies = 1;
            settings.Printer = null;
            settings.Submit = (_, _, _, _) => new PrintResult(false, "模拟驱动拒绝");
            ExpectFailure(report, "模拟驱动拒绝");
            settings.Submit = (_, _, _, _) => throw new PrintException("模拟队列异常");
            ExpectFailure(report, "模拟队列异常");
            settings.Submit = (_, _, _, _) => null;
            ExpectFailure(report, "回执");
            settings.ShowDialog = true;
            settings.Submit = (options, prompt, pages, _) =>
            {
                if (!prompt || options.PrinterName != "报表队列")
                    throw new InvalidOperationException("普通打印没有使用报表默认队列。");
                CheckPages(pages);
                return new PrintResult(true, "模拟确认并提交。");
            };
            if (!report.Print()) throw new InvalidOperationException("普通打印确认后未提交页面。");
            settings.Submit = (options, prompt, _, _) => prompt && options.PrinterName == "报表队列"
                ? null : throw new InvalidOperationException("对话框没有收到默认队列设置。");
            if (report.Print()) throw new InvalidOperationException("取消打印不能报告提交成功。");
            ModalDispatcher.Run(() => CheckPendingConfirmationAsync(file));
            CheckNestedDrawing();
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>模拟系统打印对话框的嵌套调度，刷新或取消后不能写入已失效的旧页。</summary>
    /// <param name="file">与正常打印测试共用的两页模板。</param>
    /// <returns>覆盖换稿、取消和新批次正常提交的离线操作。</returns>
    private static async Task CheckPendingConfirmationAsync(string file)
    {
        using var report = new ArtsReport.Wpf.Report();
        await report.LoadAsync(file);
        var original = await report.PrepareAsync();
        using var cancellation = new CancellationTokenSource();
        int dialogs = 0, writes = 0;
        PrintSettings settings = new()
        {
            Submit = (_, prompt, pages, _) =>
            {
                if (!prompt) throw new InvalidOperationException("预览跳过了系统选机确认。");
                // 在“打开对话框”和“用户点击打印”之间重入 STA，模拟宿主在此时刷新或关窗。
                if (++dialogs == 1) ModalDispatcher.Run(async () => { await report.PrepareAsync(); });
                else if (dialogs == 2) cancellation.Cancel();
                pages.VerifySubmission();
                writes++;
                return new PrintResult(true, "离线接收成功。");
            },
        };
        try
        {
            await settings.PrintAsync(report, original);
            throw new InvalidOperationException("确认期间已换稿，仍打印了旧页面。");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("报表已更新", StringComparison.Ordinal)) { }
        var latest = report.PreparedPages;
        if (latest is null || ReferenceEquals(original, latest) || dialogs != 1 || writes != 0)
            throw new InvalidOperationException("换稿未阻止旧页面写入。");
        try
        {
            await settings.PrintAsync(report, latest, cancellation.Token);
            throw new InvalidOperationException("确认期间已取消，仍发送了打印作业。");
        }
        catch (OperationCanceledException error) when (error.CancellationToken == cancellation.Token) { }
        if (!await settings.PrintAsync(report, latest) || dialogs != 3 || writes != 1)
            throw new InvalidOperationException("新批次应仅在有效确认后提交一次。");
    }

    /// <summary>核对物理页宽高、矢量背景和字形、打印专用筛选及局部图片的实际大小。</summary>
    /// <param name="pages">当前作业的固定分页器。</param>
    private static void CheckPages(DocumentPaginator pages)
    {
        if (!pages.IsPageCountValid || pages.PageCount != 2 || pages.GetPage(2) != DocumentPage.Missing
            || pages.GetPage(-1) != DocumentPage.Missing || pages.PageSize != new Size(96, 192))
            throw new InvalidOperationException("打印分页与模板不符。");
        using var first = pages.GetPage(0);
        using var second = pages.GetPage(1);
        if (first.Size != new Size(96, 192) || second.Size != new Size(192, 192))
            throw new InvalidOperationException("打印页面尺寸未按毫米转换为 WPF 坐标。");
        var graphics = PrintPageDrawings.Read(first).ToArray();
        if (graphics.Any(item => item.Item is ImageDrawing))
            throw new InvalidOperationException("纯图文页面被转换成了位图。");
        var red = graphics.Single(item => item.Item is GeometryDrawing { Brush: SolidColorBrush brush }
            && brush.Color == Colors.Red);
        if (!red.Bounds.Contains(8, 8) || Math.Abs(red.Bounds.Width - 32) > .1 || Math.Abs(red.Bounds.Height - 32) > .1)
            throw new InvalidOperationException("允许打印的背景没有按原物理尺寸绘制。");
        if (!graphics.Any(item => item.Item is GeometryDrawing { Brush: SolidColorBrush ink, Geometry: StreamGeometry }
            && ink.Color == Colors.Green && item.Bounds.Width > 0 && item.Bounds.Height > 0))
            throw new InvalidOperationException("仅禁用文件导出的文字未以字形路径输出。");
        if (graphics.Any(item => item.Item is GeometryDrawing { Brush: SolidColorBrush brush } && brush.Color == Colors.Blue))
            throw new InvalidOperationException("禁止打印的内容仍出现在打印页面。");
        var logo = PrintPageDrawings.Read(second).Single(item => item.Item is ImageDrawing);
        if (logo.Item is not ImageDrawing { ImageSource: BitmapSource { IsFrozen: true, PixelWidth: 2, PixelHeight: 2 } }
            || Math.Abs(logo.Bounds.X - 8) > .1 || Math.Abs(logo.Bounds.Y - 4) > .1
            || Math.Abs(logo.Bounds.Width - 16) > .1 || Math.Abs(logo.Bounds.Height - 16) > .1)
            throw new InvalidOperationException("图片应保留原像素，并只占用指定的报表区域。");
    }

    /// <summary>在同一页叠加变换和裁剪，验证局部坐标、奇偶填充的孔洞及后续对象的状态恢复。</summary>
    private static void CheckNestedDrawing()
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var surface = new WpfPrintSurface(drawing);
            using var clip = new SKPath();
            clip.AddRect(SKRect.Create(10, 20));
            using var shape = new SKPath { FillType = SKPathFillType.EvenOdd };
            shape.AddRect(SKRect.Create(11, 8));
            shape.AddCircle(5, 3, 1);
            surface.Save();
            surface.Translate(24, 8);
            surface.Clip(clip);
            surface.Save();
            surface.Translate(10, 0);
            surface.Rotate(90);
            surface.Scale(1, 2);
            surface.Fill(shape, SKColors.Red);
            surface.Restore();
            surface.Restore();
            surface.Fill(shape, SKColors.Blue);
        }

        var bounds = new Rect(0, 0, 96, 96);
        using var page = new DocumentPage(visual, bounds.Size, bounds, bounds);
        var items = PrintPageDrawings.Read(page).ToArray();
        // 旋转后宽度为 16，左侧有 6 个单位落在上层裁剪框之外。
        if (items.Length != 2 || Math.Abs(items[0].Bounds.Left - 24) > .01 || Math.Abs(items[0].Bounds.Top - 8) > .01
            || Math.Abs(items[0].Bounds.Width - 10) > .01 || Math.Abs(items[0].Bounds.Height - 11) > .01)
            throw new InvalidOperationException("打印页的嵌套变换或裁剪范围不正确。");
        if (items[1].Bounds != new Rect(0, 0, 11, 8)
            || items[1].Item is not GeometryDrawing { Geometry: StreamGeometry shapeGeometry }
            || shapeGeometry.FillContains(new Point(5, 3)) || !shapeGeometry.FillContains(new Point(1, 1)))
            throw new InvalidOperationException("打印绘图未恢复初始坐标，或丢失了轮廓中的孔洞。");
    }

    /// <summary>即使调用方忽略布尔结果，非取消类失败也必须抛出原始诊断。</summary>
    /// <param name="report">已注入离线接收器的报表。</param>
    /// <param name="expected">期望在异常中保留的诊断文本。</param>
    private static void ExpectFailure(Report report, string expected)
    {
        try { report.Print(); }
        catch (PrintException error) when (error.Message.Contains(expected, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"打印未正确抛出预期错误“{expected}”。");
    }
}

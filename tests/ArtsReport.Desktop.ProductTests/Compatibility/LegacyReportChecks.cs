using System.Data;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;
using FastReport;
using FastReport.Export.Image;
using FastReport.Export.Pdf;
using FastReport.Utils;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>按旧宿主顺序在真实 STA 调度上下文运行同步 API，只替换窗口交互和打印队列。</summary>
internal static class LegacyReportChecks
{
    /// <summary>在同一个界面调度线程运行兼容性检查。</summary>
    /// <returns>兼容检查全部结束或出现原始异常的任务。</returns>
    internal static Task RunAsync() => RunOnStaAsync(() =>
    {
        RunReceipt();
        LegacyPrintingChecks.Run();
        LegacyContinuationChecks.Run();
    });

    /// <summary>将调度死锁转为有界测试失败。线程为后台线程，不阻止失败进程退出。</summary>
    /// <param name="action">仅在调度线程运行的测试或测量。</param>
    /// <returns>操作完成或抛出原始异常的任务。</returns>
    internal static Task RunOnStaAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception error) { done.SetException(error); }
            finally { dispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    /// <summary>在每次运行独立的目录验证模板保护、注册顺序、快照生命周期和两种同步窗口。</summary>
    private static void RunReceipt()
    {
        string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ReportTemp", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string path = Path.Combine(root, "receipt.frx");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", "LegacyReceipt.frx"), path);
            byte[] original = File.ReadAllBytes(path);
            LegacyPageNumberChecks.Run(root);
            LegacyPictureChecks.Run(root);
            CheckLocale(root);
            using var data = new DataSet();
            var items = data.Tables.Add("Items");
            items.Columns.Add("Product", typeof(string));
            items.Columns.Add("Amount", typeof(object));
            items.Rows.Add("SAMPLE_ROW", DBNull.Value);
            var windows = new LegacyReportWindows();
            using (var design = new Report(windows) { ConvertNulls = true })
            {
                design.RegisterData(data, "ds");
                design.FileName = Path.Combine(root, "new.frx");
                design.PrintSettings.ShowDialog = true;
                Check(!design.Design(true) && windows.Target == design.FileName && !File.Exists(design.FileName), "新建未保留目标或放弃时写入文件。");
            }

            using (var report = new Report(windows) { ConvertNulls = false })
            {
                report.RegisterData(data, "ds");
                report.Load(path);
                Check(report.Prepare(), "兼容准备没有完成。");
                items.Rows[0][0] = "AFTER";
                report.Show(true);
                Check(windows.Texts.SequenceEqual(["SAMPLE_ROW", "", "END"]), "注册名映射、空值或快照不正确，实际为 " + string.Join("|", windows.Texts));
                CheckFiles(report, root, path);
                report.ConvertNulls = true;
                report.Show(true);
                Check(windows.Texts.SequenceEqual(["AFTER", "0", "END"]), "重新准备的空值转换或数据刷新失败，实际为 " + string.Join("|", windows.Texts));
                Reject<IOException>(() => report.Load(Path.Combine(root, "missing.frx")));
                report.Show(true);
                Check(windows.Texts[0] == "AFTER", "加载失败破坏已有报表。");
            }
            Check(items.Rows[0].IsNull(1) && original.SequenceEqual(File.ReadAllBytes(path)), "宿主数据或模板被改写。");
            Check(!Directory.EnumerateFiles(root, "*.bak").Any(), "只读操作不应生成模板备份。");
            using var disposed = new Report();
            disposed.Dispose();
            Reject<ObjectDisposedException>(() => disposed.Load(path));
            Reject<InvalidDataException>(() => ModalDispatcher.Run(async () =>
            {
                await Task.Yield();
                throw new InvalidDataException("模拟窗口关闭异常。");
            }));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>回读物理分辨率和文件签名，模拟后续分页文件冲突并检查回滚范围。</summary>
    /// <param name="report">已经准备成功的报表。</param>
    /// <param name="root">隔离的输出目录。</param>
    /// <param name="template">禁止覆盖的模板路径。</param>
    private static void CheckFiles(Report report, string root, string template)
    {
        string path = Path.Combine(root, "report.png");
        using var image = new ImageExport { Resolution = 300 };
        report.Export(image, path);
        Check(image.GeneratedFiles.SequenceEqual([path, Path.Combine(root, "report.2.png")]), "图片清单不完整或页码顺序错误。");
        using var pdf = new PDFExport();
        string pdfFile = Path.Combine(root, "report.pdf");
        report.Export(pdf, pdfFile);
        Check(File.ReadAllBytes(pdfFile).AsSpan().StartsWith("%PDF-"u8), "导出未生成 PDF。");
        Reject<IOException>(() => report.Export(pdf, template));
        string[] pages = image.GeneratedFiles.ToArray();
        CheckImage(pages[0], 600, 300);
        CheckImage(pages[1], 300, 600);
        string conflict = Path.Combine(root, "conflict.2.png");
        File.WriteAllText(conflict, "已有文件");
        string first = Path.Combine(root, "conflict.png");
        Reject<IOException>(() => report.Export(image, first));
        Check(!File.Exists(first) && File.ReadAllText(conflict) == "已有文件" && image.GeneratedFiles.Count == 0, "冲突时误覆盖已有文件或残留清单。");
        image.Dispose();
        Reject<ObjectDisposedException>(() => report.Export(image, path));
        Check(pages.All(File.Exists), "释放导出器不应删除已移交的页面。");
    }

    /// <summary>用独立 WPF 解码器验证媒体类型、像素和实际 DPI。</summary>
    /// <param name="path">已生成的 PNG 路径。</param>
    /// <param name="width">预期像素宽度。</param>
    /// <param name="height">预期像素高度。</param>
    private static void CheckImage(string path, int width, int height)
    {
        using var file = File.OpenRead(path);
        var page = new PngBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Single();
        Check(page.PixelWidth == width && page.PixelHeight == height && Math.Abs(page.DpiX - 300) < .1
            && Math.Abs(page.DpiY - 300) < .1, $"PNG 物理尺寸有误，实际 {page.PixelWidth}×{page.PixelHeight}，{page.DpiX} DPI。");
    }

    /// <summary>验证 FRL 文本、任务栏开关以及拒绝外部实体后保留上次资源。</summary>
    /// <param name="root">测试文件所在目录。</param>
    private static void CheckLocale(string root)
    {
        string path = Path.Combine(root, "Chinese (Simplified).frl");
        File.WriteAllText(path, """<Locale><Preview Text="预览报表"><Print Text="打印报表"/></Preview></Locale>""");
        Res.LoadLocale(path);
        Config.PreviewSettings.ShowInTaskbar = false;
        Check(!Config.PreviewSettings.ShowInTaskbar && Res.GetText("", "Preview") == "预览报表", "兼容窗口设置没有生效。");
        Config.PreviewSettings.ShowInTaskbar = true;
        File.WriteAllText(path, "<!DOCTYPE x><Locale/>");
        Reject<XmlException>(() => Res.LoadLocale(path));
        Check(Res.GetText("", "Preview", "Print") == "打印报表", "无效语言包覆盖了正常资源。");
    }

    /// <summary>断言错误未被吞掉，其他类型异常保持原始堆栈。</summary>
    /// <typeparam name="T">预期异常。</typeparam>
    /// <param name="action">必须失败的旧调用。</param>
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("未收到预期异常 " + typeof(T).Name);
    }

    /// <summary>验证可观察结果并保留具体失败原因。</summary>
    /// <param name="condition">必须满足的条件。</param>
    /// <param name="message">条件不满足时的诊断。</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

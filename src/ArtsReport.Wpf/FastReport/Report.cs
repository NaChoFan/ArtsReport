using System.Data;
using FastReport.Export.Image;
using FastReport.Export.Pdf;
using ProductReport = ArtsReport.Wpf.Report;

namespace FastReport;

/// <summary>旧 WPF 调用的同步入口。每个实例串行处理一份模板，渲染、窗口和保存使用产品报表。</summary>
public sealed class Report : IDisposable
{
    private readonly ArtsReport.Integration.IReportWindowService? _windows;
    private ProductReport? _product;
    private DataSet? _data;
    private string _name = "Data";
    private string? _fileName;
    private bool _convertNulls = true;
    private bool _prepared;
    private bool _disposed;

    /// <summary>创建独立的 WPF 兼容报表，加载或设计之前不创建窗口和文件。</summary>
    public Report() { }

    /// <summary>通过产品窗口协议替换实际交互，保留加载、准备、模态调度与设计保存流程。</summary>
    /// <param name="windows">仅供同程序集或友元在隔离环境提供的窗口服务。</param>
    internal Report(ArtsReport.Integration.IReportWindowService windows) => _windows = windows;

    /// <summary>是否在取行时把数据库空值转换为字段类型的默认值。修改后须重新准备。</summary>
    public bool ConvertNulls
    {
        get => _convertNulls;
        set
        {
            ThrowIfDisposed();
            if (_convertNulls == value) return;
            _convertNulls = value;
            if (_product is not null) _product.ConvertDataSetNulls = value;
            _prepared = false;
        }
    }

    /// <summary>当前模板路径。新建时仅指定保存目标，首次显式保存前不创建文件。</summary>
    public string? FileName
    {
        get { ThrowIfDisposed(); return _product?.FileName ?? _fileName; }
        set
        {
            ThrowIfDisposed();
            string? path = string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
            if (string.Equals(FileName, path, StringComparison.OrdinalIgnoreCase)) return;
            _fileName = path;
            if (_product is null) return;
            _product.FileName = path;
            if (path is not null) _product.ProtectDesignerFile(true);
        }
    }

    /// <summary>当前实例预览与直接打印共用的设备、份数和交互设置。</summary>
    public PrintSettings PrintSettings { get; } = new();

    /// <summary>登记宿主的数据集，允许先注册再加载 FRX。调用方持有数据，并负责在窗口关闭后释放。</summary>
    /// <param name="data">一个报表实例使用的一组业务表。</param>
    /// <param name="name">FRX 注册域，如 ds，表按域名和表名绑定。</param>
    public void RegisterData(DataSet data, string name)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _product?.RegisterData(data, name, true);
        _data = data;
        _name = name;
        _prepared = false;
    }

    /// <summary>严格加载本地模板，按真实字典绑定预先登记的数据集，不执行模板脚本。</summary>
    /// <param name="fileName">宿主提供的模板路径。</param>
    public void Load(string fileName)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        Open(Path.GetFullPath(fileName));
    }

    /// <summary>在独立产品实例中完成整次加载和绑定。空路径表示打开设计草稿，保留指定的首次保存目标。</summary>
    /// <param name="path">已有模板的绝对路径，或用于新设计的空值。</param>
    private void Open(string? path)
    {
        var candidate = new ProductReport { ConvertDataSetNulls = _convertNulls };
        try
        {
            if (path is null)
            {
                candidate.Clear();
                candidate.Document.Pages.AddRange(ArtsReport.Core.ReportDocumentFactory.CreateBlank().Pages);
                candidate.FileName = _fileName;
            }
            else
            {
                Run(() => candidate.LoadAsync(path));
                if (Path.GetDirectoryName(path) is { } directory)
                    candidate.ReadLegacyPicture = file => LocalPictureReader.Read(directory, file);
            }

            if (candidate.FileName is not null) candidate.ProtectDesignerFile(path is null);
            if (_data is not null) candidate.RegisterData(_data, _name, true);
            var windows = (ArtsReport.Wpf.Services.ReportWindowService)candidate.Windows!;
            windows.LegacyPrintSettings = PrintSettings;
            if (_windows is not null) candidate.Windows = _windows;
        }
        catch
        {
            candidate.Dispose();
            throw;
        }

        _product?.Dispose();
        _product = candidate;
        _fileName = candidate.FileName;
        _prepared = false;
    }

    /// <summary>重新读取业务行并分页，失败直接抛出原异常，不再允许导出此前的结果。</summary>
    /// <returns>本次准备完成后返回真。</returns>
    public bool Prepare()
    {
        ProductReport report = RequireReport();
        _prepared = false;
        report.LegacyPageNumberFormatter = Utils.Res.CreatePageNumberFormatter();
        report.UseLegacyTextLayout = true;
        Run(() => report.PrepareAsync());
        _prepared = true;
        return true;
    }

    /// <summary>显示内置 WPF 预览，直到窗口关闭并完成资源清理。</summary>
    /// <param name="modal">旧宿主使用 true，当前仅支持模态预览。</param>
    public void Show(bool modal)
    {
        if (!modal) throw new NotSupportedException("当前仅支持模态报表预览。");
        ProductReport report = PreparedReport();
        ModalDispatcher.Run(() => report.ShowPreparedAsync());
    }

    /// <summary>打开内置 WASM 设计器。已加载模板在显式保存时备份，新文件首次保存不得覆盖。</summary>
    /// <param name="modal">旧宿主使用 true，当前仅支持模态设计。</param>
    /// <returns>本次窗口内至少一次保存成功时为真。</returns>
    public bool Design(bool modal)
    {
        ThrowIfDisposed();
        if (!modal) throw new NotSupportedException("当前仅支持模态报表设计。");
        if (_product is null) Open(null);
        ProductReport report = RequireReport();
        int version = report.DesignSaveVersion;
        _prepared = false;
        ModalDispatcher.Run(() => report.DesignAsync());
        return version != report.DesignSaveVersion;
    }

    /// <summary>按本实例的打印设置提交准备页。后端失败抛出异常，即使旧调用方忽略返回值也可感知失败。</summary>
    /// <returns>提交成功为真，用户取消打印对话框为假。</returns>
    public bool Print() => SubmitPrint(null);

    /// <summary>按已印记录数和纸面位置单次断打。原准备页和导出不变，后续普通打印仍为整单。</summary>
    /// <param name="continuation">本次断打参数。数据本身只有新增记录时，已印记录数填零。</param>
    /// <returns>提交成功返回真，用户取消打印对话框返回假。</returns>
    /// <exception cref="ArgumentNullException">未提供断打设置。</exception>
    /// <exception cref="InvalidOperationException">未加载模板或没有可供断打的数据。</exception>
    public bool PrintContinuation(ArtsReport.Core.PrintContinuation continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        return SubmitPrint(continuation);
    }

    /// <summary>在同一 STA 调度边界取得并提交当前作业，明确选定正常打印或独立重排。</summary>
    /// <param name="continuation">空值表示使用整单准备页，非空表示仅本次断打。</param>
    /// <returns>打印后端是否确认提交。</returns>
    private bool SubmitPrint(ArtsReport.Core.PrintContinuation? continuation)
    {
        ProductReport report = PreparedReport();
        bool submitted = false;
        ModalDispatcher.Run(async () =>
        {
            submitted = continuation is null
                ? await PrintSettings.PrintAsync(report)
                : await PrintSettings.PrintAsync(report, await report.PrepareContinuationAsync(continuation));
        });
        return submitted;
    }

    /// <summary>将准备结果写入单个 PDF 文件，不重查数据。</summary>
    /// <param name="export">本次 PDF 导出对象。</param>
    /// <param name="fileName">输出路径，不得指向模板文件。</param>
    public void Export(PDFExport export, string fileName)
    {
        ArgumentNullException.ThrowIfNull(export);
        Write(export.WriteAsync, fileName, ".pdf");
    }

    /// <summary>按物理页生成 PNG 并在导出对象上登记本次文件路径。</summary>
    /// <param name="export">包含 DPI 和生成清单的图片导出对象。</param>
    /// <param name="fileName">第一页文件路径。</param>
    public void Export(ImageExport export, string fileName)
    {
        ArgumentNullException.ThrowIfNull(export);
        export.Reset();
        Write(export.WriteAsync, fileName, ".png");
    }

    /// <summary>在导出器开始写入前校验准备状态和目标路径，防止旧调用误覆盖原模板。</summary>
    /// <param name="write">实际产品导出操作。</param>
    /// <param name="fileName">宿主指定的输出路径。</param>
    /// <param name="extension">与导出器一致的文件扩展名，防止错选模板目标。</param>
    private void Write(Func<ProductReport, string, Task> write, string fileName, string extension)
    {
        ProductReport report = RequireReport();
        if (!_prepared) throw new InvalidOperationException("请先成功准备报表后再导出。");
        string path = Path.GetFullPath(fileName);
        if (string.Equals(path, FileName, StringComparison.OrdinalIgnoreCase))
            throw new IOException("导出目标不能覆盖原报表模板。");
        if (!string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"导出文件扩展名必须为 {extension}。", nameof(fileName));
        Run(() => write(report, path));
    }

    /// <summary>直接打印和预览可省略显式准备，已有准备结果由同一实例复用。</summary>
    /// <returns>已成功准备的产品报表。</returns>
    private ProductReport PreparedReport()
    {
        if (!_prepared) Prepare();
        return RequireReport();
    }

    /// <summary>拒绝在没有模板时意外输出空白报表。</summary>
    /// <returns>当前已加载的产品实例。</returns>
    private ProductReport RequireReport()
    {
        ThrowIfDisposed();
        return _product ?? throw new InvalidOperationException("请先加载报表模板。");
    }

    /// <summary>非界面操作在线程池启动，使产品异步调用不捕获等待中的宿主调度上下文。</summary>
    /// <param name="operation">不需要 UI 线程的模板、分页或导出操作。</param>
    private static void Run(Func<Task> operation) => Task.Run(operation).GetAwaiter().GetResult();

    /// <summary>已关闭的兼容实例不允许通过重新加载恢复。</summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>释放产品报表与数据引用，保留宿主数据集以及已完成的输出文件。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _product?.Dispose();
        _product = null;
        _data = null;
    }
}

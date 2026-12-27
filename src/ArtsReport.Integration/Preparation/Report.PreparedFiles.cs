using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;

namespace ArtsReport.Integration;

public partial class Report
{
    private bool _preparedFileOperation;

    /// <summary>把当前准备页保存为未压缩FPX文件，不重新Prepare；完整验证后同目录临时文件提交。支持文字、基础图形及已嵌入静态图片，未支持组件明确拒绝。</summary>
    /// <param name="path">准备结果文件路径，不是模板路径。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>保存完成任务，不启动窗口或打印。</returns>
    public Task SavePreparedAsync(string path, CancellationToken cancellationToken = default) => SavePreparedAsync(path, null, cancellationToken);

    /// <summary>按单次策略保存XML/Gzip准备文件，先完整验证再原子替换；不重新取数或改变默认保存策略。</summary>
    /// <param name="path">宿主批准的目标路径。</param>
    /// <param name="options">本次保存策略，null为未压缩；显式三参数避免default令牌歧义。</param>
    /// <param name="cancellationToken">合作取消，提交后迟到取消不抹去保存事实。</param>
    /// <returns>文件提交完成任务。</returns>
    public Task SavePreparedAsync(string path, FpxWriteOptions? options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return SavePreparedCoreAsync(async (layout, info, token) =>
        {
            using MemoryStream buffer = new();
            await new FpxPreparedLayoutWriter().WriteWithInfoAsync(buffer, layout, info, options, token).ConfigureAwait(false);
            await WriteFileAtomicallyAsync(path, buffer.ToArray(), token, (temporary, destination) =>
            {
                // 文件提交与Dispose互斥，不能在释放后迟到覆盖旧文件；流不承诺可回滚。
                lock (_preparationGate) { ThrowIfDisposed(); token.ThrowIfCancellationRequested(); File.Move(temporary, destination, true); }
            }).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>把当前准备页写到宿主流当前位置，验证完成才写；不关闭/清空流，写入中断可能留下部分字节，失败不改变准备缓存。</summary>
    /// <param name="stream">调用方拥有的可写流。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>保存完成任务，不重新取数或执行脚本。</returns>
    public Task SavePreparedAsync(Stream stream, CancellationToken cancellationToken = default) => SavePreparedAsync(stream, null, cancellationToken);

    /// <summary>按单次策略把XML/Gzip准备结果写到流当前位置；压缩完整验证才写，失败不改变准备缓存。</summary>
    /// <param name="stream">调用方拥有的可写流，不清空或关闭，实际写入失败可能留下部分字节。</param>
    /// <param name="options">单次保存策略，null为未压缩，不保存在Report实例。</param>
    /// <param name="cancellationToken">合作取消令牌。</param>
    /// <returns>验证及写入任务，不重新Prepare。</returns>
    public Task SavePreparedAsync(Stream stream, FpxWriteOptions? options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(stream);
        return SavePreparedCoreAsync((layout, info, token) => new FpxPreparedLayoutWriter().WriteWithInfoAsync(stream, layout, info, options, token), cancellationToken);
    }

    private async Task SavePreparedCoreAsync(Func<ReportLayoutDocument, FpxReportInfo, CancellationToken, Task> write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_preparationGate) { ThrowIfDisposed(); EnsurePreparationIdle(); _preparedFileOperation = true; }
        try
        {
            ReportLayoutDocument layout; FpxReportInfo info;
            lock (_preparationGate)
            {
                // Dispose也会清空标记，必须和本次布局/信息一起判定，不能跨状态读取后误放行有损保存。
                (layout, info) = GetPreparedSnapshot();
                if (_preparedHasUnmappedMetadata) throw new InvalidOperationException("准备结果含尚未恢复的目录、资源或报表元数据，不能静默丢失后保存FPX。");
            }
            await write(layout, info, token).ConfigureAwait(false);
            // 文件提交在write的状态锁内检查；提交后不因迟到取消/Dispose伪报失败并声称旧文件仍在。
            // 调用方流可能在Dispose后完成已开始的I/O，无法回滚，也不由本实例关闭。
        }
        finally { lock (_preparationGate) _preparedFileOperation = false; }
    }

    /// <summary>加载XML/Gzip原生FPX文件到准备页，不重新取数/执行脚本；成功才替换准备结果，保留当前模板及授权，未知可视能力明确拒绝。</summary>
    /// <param name="path">准备文件路径，不作为模板加载。</param>
    /// <param name="cancellationToken">本次合作取消；失败/取消保留原准备页。</param>
    /// <returns>读取与发布完成任务，不打开窗口或打印。</returns>
    public Task LoadPreparedAsync(string path, CancellationToken cancellationToken = default) => LoadPreparedAsync(path, null, cancellationToken);

    /// <summary>按宿主指定限额加载原生FPX文件；共用唯一加载管线，三参数形式避免default令牌与选项歧义。</summary>
    /// <param name="path">准备文件路径。</param>
    /// <param name="options">结构输入/展开限额，null使用默认限额；不是输出栅格内存预算。</param>
    /// <param name="cancellationToken">本次合作取消，不由Prepare专用Abort取消。</param>
    /// <returns>原子发布准备页的任务。</returns>
    public Task LoadPreparedAsync(string path, FpxReadOptions? options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return LoadPreparedCoreAsync(async token =>
        {
            await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await new FpxPreparedLayoutReader().ReadAsync(stream, options, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>从流当前位置加载原生FPX，不关闭/定位输入，不调用Prepare；失败或取消保留模板/授权/原准备结果。</summary>
    /// <param name="stream">调用方拥有的可读流，可不可定位。</param>
    /// <param name="cancellationToken">本次合作取消令牌。</param>
    /// <returns>读取与发布完成任务，不触发宿主Start/Finish事件。</returns>
    public Task LoadPreparedAsync(Stream stream, CancellationToken cancellationToken = default) => LoadPreparedAsync(stream, null, cancellationToken);

    /// <summary>从流当前位置按显式限额加载FPX；保留流所有权，未知可视能力不降级为空白页。</summary>
    /// <param name="stream">调用方拥有的可读流。</param>
    /// <param name="options">本次结构输入/展开限额，null使用默认值。</param>
    /// <param name="cancellationToken">本次合作取消；读取中的取消依赖流遵循令牌。</param>
    /// <returns>原子发布准备页的任务。</returns>
    public Task LoadPreparedAsync(Stream stream, FpxReadOptions? options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(stream);
        return LoadPreparedCoreAsync(token => new FpxPreparedLayoutReader().ReadAsync(stream, options, token), cancellationToken);
    }

    private async Task LoadPreparedCoreAsync(Func<CancellationToken, Task<FpxPreparedLayoutDocument>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_preparationGate)
        {
            ThrowIfDisposed(); EnsurePreparationIdle();
            _preparedFileOperation = true;
        }
        try
        {
            FpxPreparedLayoutDocument next = await read(token).ConfigureAwait(false);
            lock (_preparationGate)
            {
                ThrowIfDisposed(); token.ThrowIfCancellationRequested();
                // 与换模板不同：只替换准备页，不退役模板脚本、改运行参数或宣称恢复未支持的资源/目录API。
                _prepared = next.Layout; _preparedInfo = next.ReportInfo;
                _lastPreparationDiagnostic = null;
                _preparedHasUnmappedMetadata = HasUnmappedPreparedMetadata(next);
                // 与布局一同发布来源；读入开始、失败或取消都不能把旧模板误标成FPX。
                _isLoadPrepared = true;
                _needRefresh = false;
            }
        }
        finally { lock (_preparationGate) _preparedFileOperation = false; }
    }

    // 调用方均持有状态锁；读取期间不允许异步交错的Prepare/换模板/脚本调用污染本次发布。
    private void EnsurePreparedFileIdle()
    {
        if (_preparedFileOperation) throw new InvalidOperationException("准备文件正在读写，请等待结束后再修改、准备或调用报表脚本。");
    }

    private static bool HasUnmappedPreparedMetadata(FpxPreparedLayoutDocument document) =>
        !document.Source.ReportInfoFullyMapped ||
        // 仅产品分区经过准备布局读取器的完整大纲校验，未知商业目录仍禁止有损另存。
        document.Source.SourceXml.Root!.Elements().Any(element => element.Name.LocalName is not ("pages" or "sourcepages" or "dictionary" or "ArtsReport.Outlines") &&
            !(element.Name.LocalName == "blobstore" && document.PictureResourcesMapped) &&
            (element.Name.LocalName is not ("bookmarks" or "outline" or "blobstore") || element.HasAttributes || element.HasElements || !string.IsNullOrWhiteSpace(element.Value)));
}

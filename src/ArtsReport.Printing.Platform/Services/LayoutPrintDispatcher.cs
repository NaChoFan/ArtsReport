using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>托管报表和原生调用共用打印视图、联次拆分和提交策略。</summary>
internal static class LayoutPrintDispatcher
{
    /// <summary>选用报表默认队列及拆分联次时保留其他显式打印参数，仍由最终后端校验其能力。</summary>
    /// <param name="source">原始设置。</param>
    /// <param name="printerName">此作业的队列名，空值表示系统默认。</param>
    /// <param name="copies">本次交给驱动的份数。</param>
    /// <returns>独立的选项副本。</returns>
    internal static PrintOptions CopyPrintOptions(PrintOptions source, string? printerName, int copies) => new()
    {
        Copies = copies, PrinterName = printerName, PageRange = source.PageRange,
        Duplex = source.Duplex, Orientation = source.Orientation, PaperName = source.PaperName,
    };

    /// <summary>过滤非打印对象。含联次名称时按份提交，其他作业保留驱动份数。</summary>
    /// <param name="service">唯一的打印后端，不在失败后切换队列或重试。</param>
    /// <param name="layout">本批次已经准备的完整页面。</param>
    /// <param name="name">交给打印队列的作业名称。</param>
    /// <param name="options">已确定目标队列和份数的打印设置。</param>
    /// <param name="cancellationToken">取消后停止发起新作业，已提交的作业不会撤回。</param>
    /// <returns>单个作业的原始回执，或多个联次的整批提交结果。</returns>
    /// <exception cref="PrintException">份数无效或逐联打印中断，后者保留原始异常。</exception>
    /// <exception cref="OperationCanceledException">联间或提交期间取消，存在已尝试联次时说明受理情况。</exception>
    internal static async Task<PrintResult> PrintAsync(IPrintService service, ReportLayoutDocument layout, string name,
        PrintOptions options, CancellationToken cancellationToken)
    {
        if (options.Copies is < 1 or > 99) throw new PrintException("打印份数必须在 1 至 99 之间。");
        var first = new LayoutOutputFilter(RenderPurpose.Print, cancellationToken);
        var view = first.Select(layout);
        var batch = options.Copies > 1 && first.HasNamedCopies ? new NamedCopyReceipt(options) : null;
        // 逐联等待期间调用方可能重用选项。先固定本批次目标，再为后端的每个作业创建独立副本。
        if (batch is not null) options = CopyPrintOptions(options, options.PrinterName, 1);
        for (int index = 1; ; index++)
        {
            bool attempted = false;
            PrintResult result;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (index > 1)
                    view = new LayoutOutputFilter(RenderPurpose.Print, cancellationToken) { CopyIndex = index }.Select(layout);
                var job = new PrintJob
                {
                    Name = name, ContentKind = PrintJobContentKind.Layout, Layout = view,
                    Options = batch is null ? options : CopyPrintOptions(options, options.PrinterName, 1),
                };
                // 调用后端前仍能确定这一份未尝试。进入后端后发生中断时不得假定未提交。
                cancellationToken.ThrowIfCancellationRequested();
                attempted = true;
                result = await service.PrintAsync(job, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (batch is not null && (attempted || index > 1) && error is not OutOfMemoryException)
            {
                string message = batch.Interrupted(attempted, error.Message);
                if (error is OperationCanceledException canceled)
                    throw new OperationCanceledException(message, canceled, canceled.CancellationToken);
                throw new PrintException(message, error);
            }
            if (batch is null) return result;
            if (batch.Record(result) is { } receipt) return receipt;
        }
    }
}

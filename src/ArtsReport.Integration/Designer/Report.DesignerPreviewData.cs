using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration.Designer;

namespace ArtsReport.Integration;

public partial class Report
{
    private string? _designerPreviewJson;
    private ReportDocument? _designerPreviewOwner;
    private ReportDataSource[] _designerPreviewSources = [];
    private bool _designerPreviewRequired;
    private bool _suppressTablePreview;
    private int _designerPreviewVersion;

    /// <summary>显式提供设计器临时预览 JSON，优先于自动表快照，不连接数据库或写入模板。</summary>
    /// <param name="content">版本1信封，包含全部启用源的数据与可选标量参数；UTF8最多1MiB。</param>
    /// <param name="cancellationToken">预取消不改变现有授权；开始替换后失败或取消会撤下旧授权。</param>
    /// <remarks>须先加载模板。加载另一模板/Clear/Dispose释放数据；设计保存后重新打开需再次明确提供。与运行Prepare/Show的数据绑定相互独立。</remarks>
    public async Task SetDesignerPreviewDataAsync(string content, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        ReportDocument owner = Document;
        ResetDesignerPreviewData(true);
        int version = _designerPreviewVersion;
        ReportPreviewData candidate = ReportPreviewData.Parse(owner, content);
        await candidate.ResolveAsync(owner, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); ThrowIfDisposed();
        if (version != _designerPreviewVersion || !ReferenceEquals(owner, _document))
            throw new InvalidOperationException("设计器预览数据所属报告已改变，请重新提供。");
        _designerPreviewJson = content;
        _designerPreviewOwner = owner;
        _designerPreviewSources = owner.DataSources.Where(source => source.Enabled).ToArray();
    }

    /// <summary>撤下临时样本并关闭当前模板的自动表快照，不修改运行绑定或已打开的设计窗口。</summary>
    /// <remarks>之后打开设计器沿用模板正常取数政策。加载另一模板会重置此选择，显式提供样本仍可用于预览。</remarks>
    public void ClearDesignerPreviewData()
    {
        ThrowIfDisposed(); ResetDesignerPreviewData(false);
        _suppressTablePreview = true;
    }

    private void ResetDesignerPreviewData(bool required)
    {
        _designerPreviewJson = null; _designerPreviewOwner = null; _designerPreviewSources = [];
        _designerPreviewRequired = required; unchecked { _designerPreviewVersion++; }
    }

    /// <summary>无交互宿主保持超限时报错的行为，不能代替用户决定忽略样本。</summary>
    /// <param name="cancellationToken">取消本次输入准备。</param>
    /// <returns>经验证的模板与临时数据。</returns>
    internal async Task<DesignerInput> GetDesignerInputAsync(CancellationToken cancellationToken) =>
        await GetInteractiveDesignerInputAsync(null, cancellationToken).ConfigureAwait(false)
        ?? throw new OperationCanceledException(cancellationToken);

    /// <summary>为桌面窗口配对模板与临时数据。仅当自动表快照超限时，才允许本次窗口经确认后仅编辑字段和版式。</summary>
    /// <param name="confirmSchemaOnly">在调用窗口中确认是否继续。未提供时保持无交互调用的容量错误。</param>
    /// <param name="cancellationToken">窗口关闭或调用方取消时终止准备。</param>
    /// <returns>当前窗口独立的模板和完整快照。用户拒绝继续时返回空，不修改报表或后续窗口授权。</returns>
    /// <exception cref="InvalidOperationException">显式样本失效，或确认期间模板和预览授权已变化。</exception>
    internal async Task<DesignerInput?> GetInteractiveDesignerInputAsync(
        Func<string, Task<bool>>? confirmSchemaOnly, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        ReportDocument? owner = _document;
        int version = _designerPreviewVersion;
        string? data = _designerPreviewJson;
        if (_designerPreviewRequired && (data is null || owner is null || !ReferenceEquals(owner, _designerPreviewOwner) ||
            !owner.DataSources.Where(source => source.Enabled).SequenceEqual(_designerPreviewSources)))
            throw new InvalidOperationException("设计器预览数据授权已失效，请重新明确提供数据。");
        if (owner is not null)
        {
            if (!_designerPreviewRequired && !_suppressTablePreview)
            {
                try { data = CreateTablePreview(owner, cancellationToken); }
                catch (DesignerPreviewLimitException error)
                {
                    if (confirmSchemaOnly is null) throw new ReportDataSourceException(error.Message, error);
                    cancellationToken.ThrowIfCancellationRequested();
                    // 此处之前没有异步切换，确认交互从原生窗口线程发起。仅跳过本次自动快照，保留调用方的数据和授权。
                    bool proceed = await confirmSchemaOnly($"{error.Message}\n\n是否仅编辑字段和版式？本次不传入业务行，F5 预览需另行提供样本。")
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    ThrowIfDisposed();
                    if (!proceed) return null;
                    if (version != _designerPreviewVersion || !ReferenceEquals(owner, _document))
                        throw new InvalidOperationException("确认期间报告或预览授权已改变，请重新打开设计器。");
                    data = null;
                }
            }
            if (data is not null)
                await ReportPreviewData.Parse(owner, data).ResolveAsync(owner, cancellationToken).ConfigureAwait(false);
        }
        string content = await GetDesignerTemplateContentAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); ThrowIfDisposed();
        if (version != _designerPreviewVersion || !ReferenceEquals(owner, _document))
            throw new InvalidOperationException("打开设计器期间报告或数据已改变，请重试。");
        return new(content, data);
    }

    /// <summary>临时传输对象不是模板模型，不得持久化或写日志。</summary>
    internal sealed record DesignerInput(string TemplateContent, string? PreviewDataContent);
}

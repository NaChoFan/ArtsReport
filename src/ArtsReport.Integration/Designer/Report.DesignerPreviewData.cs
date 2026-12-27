using ArtsReport.Core;
using ArtsReport.Data;

namespace ArtsReport.Integration;

public partial class Report
{
    private string? _designerPreviewJson;
    private ReportDocument? _designerPreviewOwner;
    private ReportDataSource[] _designerPreviewSources = [];
    private bool _designerPreviewRequired;
    private int _designerPreviewVersion;

    /// <summary>显式提供设计器临时预览JSON；不枚举RegisterData对象，不连接数据库，也不写入模板或文件。</summary>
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

    /// <summary>显式退出设计器受控预览数据模式；仅释放临时JSON，不修改模板、运行绑定或已打开的设计窗口。</summary>
    /// <remarks>之后打开设计器沿用模板正常取数政策；调用方须自行确认模板来源安全。已打开窗口的数据由其会话独立管理。</remarks>
    public void ClearDesignerPreviewData()
    {
        ThrowIfDisposed(); ResetDesignerPreviewData(false);
    }

    private void ResetDesignerPreviewData(bool required)
    {
        _designerPreviewJson = null; _designerPreviewOwner = null; _designerPreviewSources = [];
        _designerPreviewRequired = required; unchecked { _designerPreviewVersion++; }
    }

    /// <summary>原生窗口一次获取配对输入，拒绝迟到模板/失效数据；不读取任何运行对象。</summary>
    internal async Task<DesignerInput> GetDesignerInputAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        ReportDocument? owner = _document;
        int version = _designerPreviewVersion;
        string? data = _designerPreviewJson;
        if (_designerPreviewRequired)
        {
            if (data is null || !ReferenceEquals(owner, _designerPreviewOwner) || owner is null ||
                !owner.DataSources.Where(source => source.Enabled).SequenceEqual(_designerPreviewSources))
                throw new InvalidOperationException("设计器预览数据授权已失效，请重新明确提供数据。");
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

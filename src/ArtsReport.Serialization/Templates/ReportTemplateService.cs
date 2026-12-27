using ArtsReport.Core;

namespace ArtsReport.Serialization;

/// <summary>
/// 提供报表模板加载和保存的统一入口。
/// </summary>
public sealed class ReportTemplateService
{
    private readonly IReadOnlyList<IReportTemplateSerializer> _serializers;

    /// <summary>
    /// 初始化 <see cref="ReportTemplateService"/> 类的新实例，并注册默认模板序列化器。
    /// </summary>
    public ReportTemplateService()
        : this([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer()])
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportTemplateService"/> 类的新实例。
    /// </summary>
    /// <param name="serializers">模板序列化器集合。</param>
    public ReportTemplateService(IEnumerable<IReportTemplateSerializer> serializers)
    {
        _serializers = serializers.ToArray();

        if (_serializers.Count == 0)
        {
            throw new ArgumentException("至少需要注册一个模板序列化器。", nameof(serializers));
        }
    }

    /// <summary>
    /// 从文件加载报表模板。
    /// </summary>
    /// <param name="path">模板文件路径。</param>
    /// <param name="options">模板加载选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>读取到的报表文档。</returns>
    public async Task<ReportDocument> LoadAsync(string path, ReportLoadOptions? options = null, CancellationToken cancellationToken = default)
    {
        await using FileStream stream = File.OpenRead(path);
        return await LoadAsync(stream, Path.GetFileName(path), options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 从流加载报表模板。
    /// </summary>
    /// <param name="stream">模板内容流。</param>
    /// <param name="fileName">模板文件名，可为空。</param>
    /// <param name="options">模板加载选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>读取到的报表文档。</returns>
    public async Task<ReportDocument> LoadAsync(Stream stream, string? fileName = null, ReportLoadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ReportLoadOptions effectiveOptions = options ?? new ReportLoadOptions();
        IReportTemplateSerializer serializer = ResolveReader(stream, fileName, effectiveOptions.Format);

        ReportDocument report = await serializer.ReadAsync(stream, effectiveOptions, cancellationToken).ConfigureAwait(false);
        ValidateParameters(report);
        effectiveOptions.LoadedFormat = serializer.Format;
        return report;
    }

    /// <summary>从UTF8正文或Base64字符串加载，支持受限单成员Gzip；复用正式解析器和策略，省略格式时按实际根节点识别，不执行脚本。</summary>
    public async Task<ReportDocument> LoadFromStringAsync(string content, string? fileName = null, ReportLoadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ReportLoadOptions effective = options ?? new();
        using MemoryStream stream = await ReportTemplateStringPayload.DecodeAsync(content, effective.MaximumStringTemplateBytes, cancellationToken).ConfigureAwait(false);
        return await LoadAsync(stream, fileName, effective, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 保存报表模板到文件。
    /// </summary>
    /// <param name="path">模板文件路径。</param>
    /// <param name="report">报表文档。</param>
    /// <param name="options">模板保存选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task SaveAsync(string path, ReportDocument report, ReportSaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        await using FileStream stream = File.Create(path);
        await SaveAsync(stream, Path.GetFileName(path), report, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 保存报表模板到流。
    /// </summary>
    /// <param name="stream">模板输出流。</param>
    /// <param name="fileName">模板文件名，可为空。</param>
    /// <param name="report">报表文档。</param>
    /// <param name="options">模板保存选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task SaveAsync(Stream stream, string? fileName, ReportDocument report, ReportSaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateParameters(report);
        ReportSaveOptions effectiveOptions = options ?? new ReportSaveOptions();
        IReportTemplateSerializer serializer = ResolveWriter(fileName, effectiveOptions.Format);

        await serializer.WriteAsync(report, stream, effectiveOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按模板保存规则校验报表，再同步捕获编辑前的模型。</summary>
    /// <param name="report">当前编辑的报表。</param>
    /// <returns>与文件格式及预览数据无关的紧凑 JSON 快照。</returns>
    /// <exception cref="ReportTemplateSerializationException">参数树存在冲突或循环。</exception>
    internal static byte[] CaptureSnapshot(ReportDocument report)
    {
        ValidateParameters(report);
        return JsonReportTemplateSerializer.WriteSnapshot(report);
    }

    /// <summary>参数树在文档替换或任何写出之前统一校验，失败不发布半棵树或部分模板。</summary>
    private static void ValidateParameters(ReportDocument report)
    {
        try { _ = ReportParameterTree.Enumerate(report.Parameters); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        { throw new ReportTemplateSerializationException("模板参数树无效，无法加载或保存。", error); }
    }

    private IReportTemplateSerializer ResolveReader(Stream stream, string? fileName, TemplateFormat requestedFormat)
    {
        if (requestedFormat != TemplateFormat.Auto)
        {
            return FindByFormat(requestedFormat);
        }

        TemplateFormat fileFormat = TemplateFormatDetector.DetectByFileName(fileName);
        if (fileFormat != TemplateFormat.Auto)
        {
            // 扩展名是用户明确选择的格式，必须优先于“<”开头的内容探测；FRX 与内部 XML
            // 都是 XML 文本，若仅按内容遍历序列化器会被普通 XML 读取器抢先误判。
            return FindByFormat(fileFormat);
        }

        TemplateFormat contentFormat = TemplateFormatDetector.DetectByContent(stream);
        if (contentFormat != TemplateFormat.Auto) return FindByFormat(contentFormat);
        IReportTemplateSerializer? serializer = _serializers.FirstOrDefault(candidate => candidate.CanRead(stream, fileName));

        return serializer ?? throw new ReportTemplateSerializationException("无法识别报表模板格式。");
    }

    private IReportTemplateSerializer ResolveWriter(string? fileName, TemplateFormat requestedFormat)
    {
        TemplateFormat format = requestedFormat == TemplateFormat.Auto
            ? TemplateFormatDetector.DetectByFileName(fileName)
            : requestedFormat;

        if (format == TemplateFormat.Auto)
        {
            format = TemplateFormat.Json;
        }

        return FindByFormat(format);
    }

    private IReportTemplateSerializer FindByFormat(TemplateFormat format)
    {
        return _serializers.FirstOrDefault(serializer => serializer.Format == format)
            ?? throw new ReportTemplateSerializationException($"当前未注册 {format} 模板序列化器。");
    }
}

using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Serialization;

/// <summary>
/// 提供 JSON 报表模板读写能力。
/// </summary>
public sealed class JsonReportTemplateSerializer : IReportTemplateSerializer
{
    // 上下文绑定后选项只读。按排版方式复用生成的类型元数据，避免每次按键重建整个模型的序列化配置。
    private static readonly ReportJsonSerializerContext Indented = CreateJsonContext(true);
    private static readonly ReportJsonSerializerContext Compact = CreateJsonContext(false);

    /// <inheritdoc />
    public TemplateFormat Format => TemplateFormat.Json;

    /// <inheritdoc />
    public bool CanRead(Stream stream, string? fileName = null)
    {
        TemplateFormat fileFormat = TemplateFormatDetector.DetectByFileName(fileName);

        if (fileFormat != TemplateFormat.Auto)
        {
            return fileFormat == TemplateFormat.Json;
        }

        return TemplateFormatDetector.DetectByContent(stream) == TemplateFormat.Json;
    }

    /// <inheritdoc />
    public async Task<ReportDocument> ReadAsync(Stream stream, ReportLoadOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            ReportDocument? report = await JsonSerializer.DeserializeAsync<ReportDocument>(
                stream,
                Indented.ReportDocument,
                cancellationToken).ConfigureAwait(false);

            return report ?? throw new ReportTemplateSerializationException("JSON 模板内容为空，无法读取报表。");
        }
        catch (JsonException exception)
        {
            throw new ReportTemplateSerializationException("JSON 模板格式无效，无法读取报表。", exception);
        }
    }

    /// <inheritdoc />
    public Task WriteAsync(ReportDocument report, Stream stream, ReportSaveOptions options, CancellationToken cancellationToken = default)
    {
        return JsonSerializer.SerializeAsync(stream, report, (options.WriteIndented ? Indented : Compact).ReportDocument, cancellationToken);
    }

    /// <summary>将已校验的模型直接编码为独立的 UTF-8 快照，供编辑历史持有。</summary>
    /// <param name="report">已通过模板参数校验的报表。</param>
    /// <returns>无缩进的 JSON 字节数组。</returns>
    internal static byte[] WriteSnapshot(ReportDocument report) =>
        JsonSerializer.SerializeToUtf8Bytes(report, Compact.ReportDocument);

    /// <summary>创建与模板读写约定一致的源生成上下文。</summary>
    /// <param name="writeIndented">是否为输出添加缩进。</param>
    /// <returns>可并发复用的序列化上下文。</returns>
    private static ReportJsonSerializerContext CreateJsonContext(bool writeIndented)
    {
        JsonSerializerOptions jsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = writeIndented,
        };

        return new ReportJsonSerializerContext(jsonOptions);
    }
}

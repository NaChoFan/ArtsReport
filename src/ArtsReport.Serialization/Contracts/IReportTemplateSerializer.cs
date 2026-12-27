using ArtsReport.Core;

namespace ArtsReport.Serialization;

/// <summary>
/// 定义报表模板序列化器，用于把外部模板格式转换为统一报表模型。
/// </summary>
public interface IReportTemplateSerializer
{
    /// <summary>
    /// 获取序列化器支持的模板格式。
    /// </summary>
    TemplateFormat Format { get; }

    /// <summary>
    /// 判断当前序列化器是否可以读取指定模板流。
    /// </summary>
    /// <param name="stream">模板内容流。</param>
    /// <param name="fileName">模板文件名，可为空。</param>
    /// <returns>可以读取时返回 true；否则返回 false。</returns>
    bool CanRead(Stream stream, string? fileName = null);

    /// <summary>
    /// 从模板流读取报表文档。
    /// </summary>
    /// <param name="stream">模板内容流。</param>
    /// <param name="options">模板加载选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>读取到的报表文档。</returns>
    Task<ReportDocument> ReadAsync(Stream stream, ReportLoadOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// 将报表文档写入模板流。
    /// </summary>
    /// <param name="report">报表文档。</param>
    /// <param name="stream">模板输出流。</param>
    /// <param name="options">模板保存选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task WriteAsync(ReportDocument report, Stream stream, ReportSaveOptions options, CancellationToken cancellationToken = default);
}

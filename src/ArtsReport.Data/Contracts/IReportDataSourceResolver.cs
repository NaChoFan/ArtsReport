using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 定义报表数据源解析器。
/// </summary>
public interface IReportDataSourceResolver
{
    /// <summary>
    /// 判断当前解析器是否支持指定数据源。
    /// </summary>
    /// <param name="dataSource">报表数据源定义。</param>
    /// <returns>支持时返回 true；否则返回 false。</returns>
    bool CanResolve(ReportDataSource dataSource);

    /// <summary>
    /// 解析报表数据源。
    /// </summary>
    /// <param name="dataSource">报表数据源定义。</param>
    /// <param name="options">数据源解析选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>解析后的运行时数据表。</returns>
    Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options, CancellationToken cancellationToken = default);
}

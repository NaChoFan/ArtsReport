namespace ArtsReport.Core;

/// <summary>
/// 定义报表数据源类型。
/// </summary>
public enum ReportDataSourceKind
{
    /// <summary>
    /// .NET 对象数据源。
    /// </summary>
    Object,

    /// <summary>
    /// JSON 数据源。
    /// </summary>
    Json,

    /// <summary>
    /// SQL 数据源。
    /// </summary>
    Sql,

    /// <summary>
    /// REST 接口数据源。
    /// </summary>
    Rest,

    /// <summary>
    /// CSV 文件数据源。
    /// </summary>
    Csv,

    /// <summary>
    /// XML 文档数据源；追加编号，保留已有数据源类型整数值。
    /// </summary>
    Xml = 5,
}

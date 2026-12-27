namespace ArtsReport.Data.Database;

/// <summary>表示数据库连接测试的执行结果。</summary>
/// <param name="Success">连接是否成功打开。</param>
/// <param name="Provider">实际使用的提供程序名称。</param>
/// <param name="ServerVersion">数据库服务器版本信息。</param>
/// <param name="ElapsedMilliseconds">连接测试耗时（毫秒）。</param>
/// <param name="Message">面向用户的中文说明或错误详情。</param>
public sealed record DatabaseConnectionTestResult(
    bool Success,
    string Provider,
    string ServerVersion,
    long ElapsedMilliseconds,
    string Message);

/// <summary>表示数据库中的一张表或视图。</summary>
/// <param name="Schema">所属架构名；SQLite/Oracle 当前用户场景可为空。</param>
/// <param name="Name">表或视图名称。</param>
/// <param name="Kind">对象类型：<c>Table</c> 或 <c>View</c>。</param>
/// <param name="QualifiedName">带架构前缀的可读名称。</param>
public sealed record DatabaseTableInfo(
    string Schema,
    string Name,
    string Kind,
    string QualifiedName);

/// <summary>表示数据库表或查询结果集中的一个列架构。</summary>
/// <param name="Name">列名称。</param>
/// <param name="NativeType">数据库原生数据类型名称。</param>
/// <param name="ClrTypeName">标准化后的 .NET CLR 类型名（例如 System.String、System.Decimal）。</param>
/// <param name="IsNullable">是否允许空值。</param>
public sealed record DatabaseColumnInfo(
    string Name,
    string NativeType,
    string ClrTypeName,
    bool IsNullable);

/// <summary>表示受限 SQL 试运行后的列架构与样本数据行。</summary>
/// <param name="Columns">从结果集自动提取的列架构。</param>
/// <param name="Rows">最多读取至上限行数的样本数据字典列表。</param>
/// <param name="Truncated">结果集是否因超过预览行上限而被截断。</param>
/// <param name="ElapsedMilliseconds">查询耗时（毫秒）。</param>
public sealed record DatabaseQueryPreviewResult(
    IReadOnlyList<DatabaseColumnInfo> Columns,
    IReadOnlyList<Dictionary<string, object?>> Rows,
    bool Truncated,
    long ElapsedMilliseconds);

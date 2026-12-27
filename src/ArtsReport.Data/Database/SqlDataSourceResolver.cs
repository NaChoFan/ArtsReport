using System.Data.Common;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供 SQL 数据源解析能力。
/// </summary>
public sealed class SqlDataSourceResolver : IReportDataSourceResolver
{
    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Sql;
    }

    /// <inheritdoc />
    public async Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!dataSource.Enabled) throw new ReportDataSourceException($"数据源 {dataSource.Name} 已禁用，不能执行 SQL。");
        if (options.CommandTimeout is < 0) throw new ReportDataSourceException("SQL 命令超时不能为负数。");
        if (options.CreateDbConnection is null)
        {
            throw new ReportDataSourceException("解析 SQL 数据源需要宿主提供数据库连接创建函数。");
        }

        await using DbConnection connection = options.CreateDbConnection(dataSource);

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = dataSource.Query ?? throw new ReportDataSourceException($"SQL 数据源 {dataSource.Name} 未设置查询语句。");
        command.CommandType = dataSource.IsStoredProcedure ? System.Data.CommandType.StoredProcedure : System.Data.CommandType.Text;
        if (options.CommandTimeout is int timeout) command.CommandTimeout = timeout;
        SqlParameterBinder.Bind(command, dataSource, options);

        // 先完成参数验证，再打开连接，错误模板无需建立数据库会话。
        cancellationToken.ThrowIfCancellationRequested();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        List<ReportDataRow> rows = [];
        await using (DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            // Provider不一定响应传入令牌。每次读取前后复核，避免取消后仍提交当前行或继续下一次I/O。
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool hasRow = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!hasRow) break;
                rows.Add(CreateRow(reader));
            }
        }
        // 读取结束/释放读取器期间也可能收到取消，不能把空表或部分结果误报成功。
        cancellationToken.ThrowIfCancellationRequested();
        // SQL Server 等驱动直到读取器关闭才填充 Output/ReturnValue，不能提前快照。
        ReportDataTable result = new(dataSource.Name, rows);
        foreach (DbParameter parameter in command.Parameters)
            if (parameter.Direction != System.Data.ParameterDirection.Input)
                result.OutputParameters[parameter.ParameterName] = parameter.Value is DBNull ? null : parameter.Value;
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private static ReportDataRow CreateRow(DbDataReader reader)
    {
        Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < reader.FieldCount; index++)
        {
            object? value = reader.IsDBNull(index) ? null : reader.GetValue(index);
            values[reader.GetName(index)] = value;
        }

        return new ReportDataRow(values);
    }
}

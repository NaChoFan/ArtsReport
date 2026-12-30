using System.Data;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>记录提供临时数据时允许试运行的查询与连接，避免换源或新加参数引用后把其他预览值传给数据库。</summary>
internal sealed class SqlPreviewScope(ReportDataSource source, ReportDataConnection connection)
{
    private readonly string _provider = connection.Provider;
    private readonly string _connectionString = connection.ConnectionString;
    private readonly string? _query = source.Query;
    private readonly string? _table = source.TableName;
    private readonly bool _procedure = source.IsStoredProcedure;

    /// <summary>快照创建时模板已声明的输入参数名称，不保存任何业务值。</summary>
    internal IReadOnlySet<string> Names { get; } = InputNames(source);

    /// <summary>检查当前数据源及试运行目标是否仍属于原会话。</summary>
    /// <param name="target">由当前数据源解析出的模板连接。</param>
    /// <returns>原连接和查询均未替换且仍启用时返回真。</returns>
    internal bool Matches(ReportDataConnection target) =>
        source.Enabled && target.Enabled && MatchesDefinition(target);

    /// <summary>校验 SQL 与连接定义，允许对尚未启用的源提取架构，但不据此授权临时参数。</summary>
    /// <param name="target">当前模板解析出的连接，连接对象本身也必须与发起查询时相同。</param>
    /// <returns>命令、表名、提供程序和连接字符串都未变化时返回真。</returns>
    internal bool MatchesDefinition(ReportDataConnection target) =>
        source.Kind == ReportDataSourceKind.Sql && source.Query == _query &&
        source.TableName == _table && source.IsStoredProcedure == _procedure &&
        ReferenceEquals(connection, target) &&
        target.Provider == _provider && target.ConnectionString == _connectionString;

    /// <summary>按 SQL 绑定器支持的直接引用查找输入参数。常量、输出参数与脚本不获得临时值。</summary>
    /// <param name="definition">待预览的 SQL 查询定义。</param>
    /// <returns>去掉表达式前缀的报表参数路径，忽略大小写。</returns>
    internal static HashSet<string> InputNames(ReportDataSource definition)
    {
        const string prefix = "Parameters.";
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in definition.Parameters)
        {
            if (parameter.Direction is not (ParameterDirection.Input or ParameterDirection.InputOutput) ||
                string.IsNullOrWhiteSpace(parameter.Expression)) continue;
            string expression = parameter.Expression.Trim();
            bool bracketed = expression.StartsWith('[') && expression.EndsWith(']');
            if (bracketed) expression = expression[1..^1];
            if (expression.Contains('[') || expression.Contains(']')) continue;
            if (expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) names.Add(expression[prefix.Length..]);
            else if (bracketed) names.Add(expression);
        }
        return names;
    }
}

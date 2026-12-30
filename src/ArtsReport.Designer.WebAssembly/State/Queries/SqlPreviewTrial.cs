using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data.Database;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>一次 SQL 试运行的身份。只保留模板定义，不复制宿主授权的临时参数或结果行。</summary>
internal sealed class SqlPreviewTrial
{
    private readonly ReportDocument _owner;
    private readonly SqlPreviewScope _scope;
    private readonly string _sourceName;
    private readonly string? _connectionName;
    private readonly string _resolvedName;
    private readonly string? _connectionExpression;
    private readonly bool _sourceEnabled;
    private readonly bool _connectionEnabled;
    private readonly string _parameterBindings;

    /// <summary>冻结请求发出时的源身份、连接、查询参数定义及其模板默认值。</summary>
    /// <param name="owner">发起试运行的文档实例，重载同一文件后也必须重新试运行。</param>
    /// <param name="source">本次查询源，不能通过同名对象替代。</param>
    /// <param name="connection">由源引用解析出的实际连接。</param>
    /// <param name="defaults">尚未应用宿主临时值的参数字典。</param>
    internal SqlPreviewTrial(ReportDocument owner, ReportDataSource source, ReportDataConnection connection,
        Dictionary<string, object?> defaults)
    {
        _owner = owner;
        Source = source;
        _scope = new SqlPreviewScope(source, connection);
        _sourceName = source.Name;
        _sourceEnabled = source.Enabled;
        _connectionName = source.ConnectionName;
        _resolvedName = connection.Name;
        _connectionEnabled = connection.Enabled;
        _connectionExpression = connection.ConnectionStringExpression;
        _parameterBindings = CaptureBindings(source, defaults);
    }

    /// <summary>当前结果唯一允许写入的模板数据源实例。</summary>
    internal ReportDataSource Source { get; }

    /// <summary>查询一旦发生变化即永久失效，即使把文本改回也需重新试运行。</summary>
    internal bool Expired { get; private set; }

    /// <summary>检查响应、应用操作或已发布的 F5 数据是否仍对应原查询。</summary>
    /// <param name="owner">当前正在编辑的文档。</param>
    /// <param name="connection">按当前引用重新定位的连接；已删除时为空。</param>
    /// <returns>对象、目标及输入均未改变时返回真。</returns>
    internal bool Matches(ReportDocument owner, ReportDataConnection? connection)
    {
        if (Expired) return false;
        try
        {
            Expired = !ReferenceEquals(owner, _owner) || !owner.DataSources.Contains(Source) ||
                Source.Name != _sourceName || Source.Enabled != _sourceEnabled || Source.ConnectionName != _connectionName ||
                connection is null || connection.Name != _resolvedName || connection.Enabled != _connectionEnabled ||
                connection.ConnectionStringExpression != _connectionExpression || !_scope.MatchesDefinition(connection) ||
                _parameterBindings != CaptureBindings(Source, ReadDefaults(owner, Source));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            // 例如参数名正在编辑而暂时冲突。撤下样本，不能使错误的参数树阻塞用户后续修正。
            Expired = true;
        }
        return !Expired;
    }

    /// <summary>仅读取本条 SQL 直接引用的模板输入，供代理请求与试运行身份校验共用。</summary>
    /// <param name="owner">声明报表参数的文档。</param>
    /// <param name="source">包含 SQL 参数表达式的源。</param>
    /// <returns>可独立覆盖的参数默认值字典，不修改原模板。</returns>
    internal static Dictionary<string, object?> ReadDefaults(ReportDocument owner, ReportDataSource source)
    {
        Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);
        if (source.Parameters.Count == 0) return values;
        var names = SqlPreviewScope.InputNames(source);
        foreach (var entry in ReportParameterTree.Enumerate(owner.Parameters))
            if (names.Contains(entry.FullName)) values[entry.FullName] = entry.Parameter.DefaultValue;
        return values;
    }

    /// <summary>使用代理的静态序列化契约比较可原地修改的参数定义，覆盖方向、类型、精度及映射等属性。</summary>
    /// <param name="source">当前模板的查询定义。</param>
    /// <param name="defaults">已引用的模板默认值，不含宿主预览参数。</param>
    /// <returns>仅用于内存比较的快照，不写日志、历史或模板。</returns>
    private static string CaptureBindings(ReportDataSource source, Dictionary<string, object?> defaults) =>
        source.Parameters.Count == 0 ? string.Empty : JsonSerializer.Serialize(
            new DatabaseProxyRequest { Parameters = source.Parameters, ParameterValues = defaults },
            DatabaseProxyJsonContext.Default.DatabaseProxyRequest);
}

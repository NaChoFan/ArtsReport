using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>表示经查询构造器校验后的不可变单表参数化 SQL 查询计划，不包含任何认证凭据。</summary>
internal sealed class SqlQueryPlan
{
    private readonly IReadOnlyList<ReportDataField> _fields;
    private readonly IReadOnlyList<ReportDataParameter> _parameters;
    private readonly string _tableName;

    /// <summary>初始化新的查询计划实例。</summary>
    /// <param name="providerName">目标数据库提供程序名称。</param>
    /// <param name="dialectDisplayName">面向用户的方言显示名称。</param>
    /// <param name="connectionName">逻辑连接名称。</param>
    /// <param name="databaseName">可选数据库名称。</param>
    /// <param name="sourceName">报表数据源名称。</param>
    /// <param name="tableName">原始表或视图名称。</param>
    /// <param name="commandText">生成的参数化只读 SELECT SQL。</param>
    /// <param name="reuseExistingConnection">是否复用模板中已有的逻辑连接。</param>
    /// <param name="fields">投影字段列表。</param>
    /// <param name="parameters">查询参数列表。</param>
    internal SqlQueryPlan(
        string providerName,
        string dialectDisplayName,
        string connectionName,
        string? databaseName,
        string sourceName,
        string tableName,
        string commandText,
        bool reuseExistingConnection,
        IReadOnlyList<ReportDataField> fields,
        IReadOnlyList<ReportDataParameter> parameters)
    {
        ProviderName = providerName;
        DialectDisplayName = dialectDisplayName;
        ConnectionName = connectionName;
        DatabaseName = databaseName;
        SourceName = sourceName;
        _tableName = tableName;
        CommandText = commandText;
        ReuseExistingConnection = reuseExistingConnection;
        _fields = fields;
        _parameters = parameters;
    }

    /// <summary>获取目标数据库提供程序名称。</summary>
    internal string ProviderName { get; }

    /// <summary>获取面向用户的方言显示名称。</summary>
    internal string DialectDisplayName { get; }

    /// <summary>获取逻辑连接名称。</summary>
    internal string ConnectionName { get; }

    /// <summary>获取可选数据库名称。</summary>
    internal string? DatabaseName { get; }

    /// <summary>获取报表数据源名称。</summary>
    internal string SourceName { get; }

    /// <summary>获取生成的参数化 SELECT 语句。</summary>
    internal string CommandText { get; }

    /// <summary>获取是否复用模板中已有的连接定义。</summary>
    internal bool ReuseExistingConnection { get; }

    /// <summary>创建不包含连接字符串和密码的逻辑连接定义。</summary>
    /// <returns>新的 <see cref="ReportDataConnection"/> 实例。</returns>
    internal ReportDataConnection CreateConnection()
    {
        ReportDataConnection connection = new()
        {
            Name = ConnectionName,
            Provider = ProviderName,
        };
        if (!string.IsNullOrWhiteSpace(DatabaseName))
            connection.ProviderOptions["Database"] = DatabaseName.Trim();
        return connection;
    }

    /// <summary>创建可直接添加到模板的 SQL 数据源副本。</summary>
    /// <returns>新的 <see cref="ReportDataSource"/> 实例。</returns>
    internal ReportDataSource CreateDataSource() => new()
    {
        Kind = ReportDataSourceKind.Sql,
        Name = SourceName,
        ConnectionName = ConnectionName,
        TableName = _tableName,
        Query = CommandText,
        Fields = _fields.Select(field => new ReportDataField
        {
            Name = field.Name,
            DisplayName = field.DisplayName,
            DataType = field.DataType,
            Enabled = field.Enabled,
        }).ToList(),
        Parameters = _parameters.Select(parameter => new ReportDataParameter
        {
            Name = parameter.Name,
            DataType = parameter.DataType,
            Expression = parameter.Expression,
        }).ToList(),
    };
}

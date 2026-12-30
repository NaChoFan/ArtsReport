using System.Data.Common;

namespace ArtsReport.Data.Database;

/// <summary>
/// 定义单个关系型数据库的连接创建与方言元数据查询适配契约。
/// </summary>
public interface IDatabaseProviderFactory
{
    /// <summary>获取数据库种类。</summary>
    DatabaseProviderKind Kind { get; }

    /// <summary>获取默认保存至模板的标准提供程序名称。</summary>
    string ProviderName { get; }

    /// <summary>创建对应数据库的未打开 <see cref="DbConnection"/> 实例。</summary>
    /// <param name="connectionString">连接字符串。</param>
    /// <returns>未打开的数据库连接。</returns>
    DbConnection CreateConnection(string connectionString);

    /// <summary>获取用于列出当前数据库全部表与视图的只读元数据查询语句（需返回 Schema、Name、Kind 三列）。</summary>
    /// <returns>元数据查询 SQL。</returns>
    string BuildListTablesSql();

    /// <summary>获取用于列出指定表列架构的只读元数据查询语句。</summary>
    /// <param name="schema">可选架构名称。</param>
    /// <param name="tableName">表或视图名称。</param>
    /// <returns>列架构查询 SQL 与可选命名参数集合。</returns>
    (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildListColumnsSql(string? schema, string tableName);

    /// <summary>按当前数据库方言对单个标识符安全加引号转义。</summary>
    /// <param name="identifier">原始架构名或表名。</param>
    /// <returns>已转义的标识符。</returns>
    string QuoteIdentifier(string identifier);

    /// <summary>按当前数据库方言构造用于数据导入的默认全表 SELECT 语句。</summary>
    /// <param name="schema">可选架构名。</param>
    /// <param name="tableName">表或视图名。</param>
    /// <returns>标准 SELECT 查询文本。</returns>
    string BuildDefaultSelectSql(string? schema, string tableName);

    /// <summary>判断数据库原生类型名对应的标准 CLR 类型名称。</summary>
    /// <param name="nativeType">数据库原生类型名。</param>
    /// <returns>标准 CLR 类型全名，例如 <c>System.String</c>。</returns>
    string MapClrTypeName(string? nativeType) => DatabaseTypeMapper.MapToClrTypeName(nativeType);
}

/// <summary>
/// 集中管理已注册的数据库提供程序工厂，支持按种类或 FastReport 提供程序名称检索。
/// </summary>
public sealed class DatabaseProviderRegistry
{
    private readonly Dictionary<DatabaseProviderKind, IDatabaseProviderFactory> _factories = [];

    /// <summary>注册或替换一种数据库提供程序工厂。</summary>
    /// <param name="factory">提供程序工厂实例。</param>
    /// <returns>当前注册表，便于链式配置。</returns>
    public DatabaseProviderRegistry Register(IDatabaseProviderFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factories[factory.Kind] = factory;
        return this;
    }

    /// <summary>按数据库种类查找已注册的提供程序工厂。</summary>
    /// <param name="kind">数据库种类。</param>
    /// <returns>匹配的工厂；未注册时返回空。</returns>
    public IDatabaseProviderFactory? Find(DatabaseProviderKind kind) =>
        _factories.TryGetValue(kind, out IDatabaseProviderFactory? factory) ? factory : null;

    /// <summary>按模板或 FRX 的提供程序名称查找已注册的提供程序工厂。</summary>
    /// <param name="providerName">提供程序名称，例如 <c>MsSqlDataConnection</c> 或 <c>MySQL</c>。</param>
    /// <returns>匹配的工厂；无法识别或未注册时返回空。</returns>
    public IDatabaseProviderFactory? Find(string? providerName) =>
        DatabaseProviderCatalog.TryParse(providerName, out DatabaseProviderKind kind) ? Find(kind) : null;

    /// <summary>解析提供程序工厂；未注册时抛出包含中文说明的 <see cref="ReportDataSourceException"/>。</summary>
    /// <param name="providerName">提供程序名称。</param>
    /// <returns>已注册的工厂实例。</returns>
    public IDatabaseProviderFactory GetRequired(string? providerName)
    {
        if (!DatabaseProviderCatalog.TryParse(providerName, out DatabaseProviderKind kind))
        {
            string supported = string.Join("、", DatabaseProviderCatalog.All.Select(item => $"{item.DisplayName} ({item.ProviderName})"));
            throw new ReportDataSourceException($"不支持的数据库提供程序“{providerName}”。当前支持：{supported}。");
        }
        return Find(kind) ?? throw new ReportDataSourceException($"当前宿主未注册 {DatabaseProviderCatalog.GetDescriptor(kind).DisplayName} 数据库驱动。");
    }

    /// <summary>移除指定种类的数据库提供程序工厂。</summary>
    /// <param name="kind">要移除的数据库种类。</param>
    /// <returns>存在并已移除时返回真，否则返回假。</returns>
    public bool Remove(DatabaseProviderKind kind) => _factories.Remove(kind);

    /// <summary>清空当前已注册的全部数据库提供程序工厂。</summary>
    public void Clear() => _factories.Clear();

    /// <summary>按数据库种类顺序返回当前已注册的全部提供程序工厂。</summary>
    /// <returns>已注册工厂列表的只读快照。</returns>
    public IReadOnlyList<IDatabaseProviderFactory> GetRegisteredFactories() =>
        _factories.Values.OrderBy(factory => factory.Kind).ToArray();

    /// <summary>获取当前已注册的全部数据库种类。</summary>
    public IReadOnlyCollection<DatabaseProviderKind> RegisteredKinds => _factories.Keys;
}

/// <summary>
/// 提供跨五大关系型数据库的原生类型到标准 .NET CLR 类型名的统一映射。
/// </summary>
public static class DatabaseTypeMapper
{
    /// <summary>将数据库原生类型文本转换为标准 CLR 类型名称。</summary>
    /// <param name="nativeType">原生类型名，例如 <c>nvarchar</c>、<c>NUMBER</c>、<c>int4</c>。</param>
    /// <returns>标准 CLR 类型全名。</returns>
    public static string MapToClrTypeName(string? nativeType)
    {
        if (string.IsNullOrWhiteSpace(nativeType)) return "System.String";
        string raw = nativeType.Trim().ToLowerInvariant();
        int paren = raw.IndexOf('(');
        string core = paren > 0 ? raw[..paren].Trim() : raw;

        if (core.Contains("bool") || core == "bit") return "System.Boolean";
        if (core is "tinyint" or "smallint" or "int2") return "System.Int16";
        if (core is "int" or "integer" or "int4" or "mediumint" or "serial" or "smallserial") return "System.Int32";
        if (core is "bigint" or "int8" or "bigserial") return "System.Int64";
        if (core is "decimal" or "numeric" or "money" or "smallmoney" or "number" or "dec") return "System.Decimal";
        if (core is "float" or "double" or "double precision" or "real" or "float4" or "float8" or "binary_double" or "binary_float") return "System.Double";
        if (core.Contains("date") || core.Contains("time") || core.Contains("timestamp")) return "System.DateTime";
        if (core is "uniqueidentifier" or "uuid") return "System.Guid";
        if (core.Contains("blob") || core.Contains("binary") || core is "bytea" or "raw" or "long raw" or "image") return "System.Byte[]";
        return "System.String";
    }
}

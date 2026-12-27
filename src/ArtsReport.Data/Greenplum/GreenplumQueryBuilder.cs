using System.Globalization;
using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Data.Greenplum;

/// <summary>按宿主提供的单库、单表和列类型清单生成只读 Greenplum 查询。构造和生成过程均不创建连接。</summary>
public sealed class GreenplumQueryBuilder
{
    /// <summary>获取设计器与宿主构造器共用的字段类型许可清单，不包含驱动专用类型编号。</summary>
    public static IReadOnlyList<string> AllowedTypes { get; } = Array.AsReadOnly(new[]
    {
        "String", "Boolean", "Int16", "Int32", "Int64", "Decimal", "Double", "Single", "DateTime", "Guid", "Byte[]",
    });

    private readonly string _connectionName;
    private readonly string _databaseName;
    private readonly string _schemaName;
    private readonly string _tableName;
    private readonly int _maximumRows;
    private readonly Dictionary<string, string> _columns = new(StringComparer.Ordinal);

    /// <summary>冻结允许访问的数据库对象。列清单和行上限由宿主决定，不能取自尚未授权的模板。</summary>
    /// <param name="connectionName">报表内的逻辑连接名称，不含连接字符串。</param>
    /// <param name="databaseName">配置后的连接必须指向的数据库名称。</param>
    /// <param name="schemaName">该表所在的数据库架构名称。</param>
    /// <param name="tableName">允许读取的单张表或视图，不带架构前缀。</param>
    /// <param name="columns">区分大小写的允许列名到 CLR 标量类型名称的映射，禁止大小写冲突。</param>
    /// <param name="maximumRows">允许返回的最大行数，必须为正数。</param>
    /// <exception cref="ArgumentException">名称、类型、行上限或列清单不符合约束。</exception>
    public GreenplumQueryBuilder(string connectionName, string databaseName, string schemaName,
        string tableName, IReadOnlyDictionary<string, string> columns, int maximumRows = 1000)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);
        _connectionName = Identifier(connectionName);
        _databaseName = Identifier(databaseName);
        _schemaName = Identifier(schemaName);
        _tableName = Identifier(tableName);
        _maximumRows = maximumRows;

        // 执行结果的字段集合忽略大小写，不能允许同名异大小写列相互覆盖。
        HashSet<string> distinct = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, type) in columns)
        {
            if (!distinct.Add(Identifier(name))) throw new ArgumentException("列名不能忽略大小写重复。", nameof(columns));
            ArgumentException.ThrowIfNullOrWhiteSpace(type);
            string scalar = type.StartsWith("System.", StringComparison.Ordinal) ? type[7..] : type;
            if (!AllowedTypes.Contains(scalar, StringComparer.Ordinal))
                throw new ArgumentException("列类型不在 Greenplum 标量类型许可清单中。", nameof(columns));
            _columns.Add(name, scalar);
        }
        if (_columns.Count == 0) throw new ArgumentException("至少需要一个允许读取的列。", nameof(columns));
    }

    /// <summary>在授权清单内生成参数化 SELECT。列名始终引用原始大小写，过滤值仅通过 ADO.NET 参数传入。</summary>
    /// <param name="sourceName">模板引用的数据源名称。</param>
    /// <param name="columns">按结果次序选择的非空列集合，不允许重复或通配符。</param>
    /// <param name="filters">以 AND 连接的条件集合。普通比较需要宿主参数，判空无需参数。</param>
    /// <param name="orderBy">可选的单列排序字段，也必须在授权清单中。</param>
    /// <param name="descending">指定排序列后是否按降序排列。</param>
    /// <param name="limit">正整数返回行数，不超过宿主上限。省略时使用上限。</param>
    /// <returns>与可修改的模板定义相互独立的只读查询计划。</returns>
    /// <exception cref="ArgumentException">存在未授权列、非法条件、无效排序或越界行数。</exception>
    public GreenplumQuery Build(string sourceName, IEnumerable<string> columns, IEnumerable<GreenplumFilter>? filters = null,
        string? orderBy = null, bool descending = false, int? limit = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        int count = limit ?? _maximumRows;
        if (count < 1 || count > _maximumRows) throw new ArgumentOutOfRangeException(nameof(limit));
        if (orderBy is null && descending) throw new ArgumentException("降序查询需要指定排序列。", nameof(descending));
        var source = new ReportDataSource
        {
            Kind = ReportDataSourceKind.Sql, ConnectionName = _connectionName,
            Name = Identifier(sourceName), TableName = _tableName,
        };
        HashSet<string> selected = new(StringComparer.Ordinal);
        foreach (string name in columns)
        {
            string type = ColumnType(name);
            if (!selected.Add(name)) throw new ArgumentException("结果列不能重复。", nameof(columns));
            source.Fields.Add(new ReportDataField { Name = name, DisplayName = name, DataType = type });
        }
        if (selected.Count == 0) throw new ArgumentException("至少需要选择一个结果列。", nameof(columns));

        // 标识符只能来自冻结清单，不能使用模板文本替换。LIMIT 仅输出经范围检查的正整数。
        var sql = new StringBuilder("SELECT ");
        sql.AppendJoin(", ", source.Fields.Select(field => $"\"{field.Name}\""));
        sql.Append($" FROM \"{_schemaName}\".\"{_tableName}\"");
        bool first = true;
        foreach (var filter in filters ?? [])
        {
            ArgumentNullException.ThrowIfNull(filter);
            sql.Append(first ? " WHERE " : " AND ");
            first = false;
            AppendFilter(sql, source, filter);
        }
        if (orderBy is not null)
        {
            _ = ColumnType(orderBy);
            sql.Append($" ORDER BY \"{orderBy}\"").Append(descending ? " DESC" : " ASC");
        }
        source.Query = sql.Append(" LIMIT ").Append(count.ToString(CultureInfo.InvariantCulture)).ToString();
        return new GreenplumQuery(_databaseName, source);
    }

    /// <summary>将一个经过核验的过滤条件写入查询，并为需要的值分配独立的命令参数。</summary>
    /// <param name="sql">仅包含当前查询的 SQL 缓冲区。</param>
    /// <param name="source">收集参数元数据的数据源。</param>
    /// <param name="filter">只允许比较单个列的过滤条件。</param>
    /// <exception cref="ArgumentException">列、操作、参数引用或判空条件不合法。</exception>
    private void AppendFilter(StringBuilder sql, ReportDataSource source, GreenplumFilter filter)
    {
        string type = ColumnType(filter.Column);
        string operation = filter.Comparison switch
        {
            GreenplumComparison.Equal => "=",
            GreenplumComparison.NotEqual => "<>",
            GreenplumComparison.LessThan => "<",
            GreenplumComparison.LessThanOrEqual => "<=",
            GreenplumComparison.GreaterThan => ">",
            GreenplumComparison.GreaterThanOrEqual => ">=",
            GreenplumComparison.IsNull => "IS NULL",
            GreenplumComparison.IsNotNull => "IS NOT NULL",
            _ => throw new ArgumentException("不支持该查询比较操作。", nameof(filter)),
        };
        sql.Append($"\"{filter.Column}\" ").Append(operation);
        if (filter.Comparison is GreenplumComparison.IsNull or GreenplumComparison.IsNotNull)
        {
            if (filter.ParameterName is not null) throw new ArgumentException("判空操作不能绑定值。", nameof(filter));
            return;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(filter.ParameterName);
        foreach (string part in filter.ParameterName.Split('.')) _ = Identifier(part);
        string name = "@p" + source.Parameters.Count.ToString(CultureInfo.InvariantCulture);
        sql.Append(' ').Append(name);
        source.Parameters.Add(new ReportDataParameter
        {
            Name = name, DataType = type, Expression = $"[Parameters.{filter.ParameterName}]",
        });
    }

    /// <summary>严格按注册时的大小写检索列定义。投影、过滤和排序共用同一许可清单。</summary>
    /// <param name="name">请求使用的列名。</param>
    /// <returns>该列统一的 CLR 标量类型名称。</returns>
    /// <exception cref="ArgumentException">指定列未注册。</exception>
    private string ColumnType(string name)
        => _columns.TryGetValue(name, out string? type) ? type : throw new ArgumentException("查询列未经宿主授权。", nameof(name));

    /// <summary>限定为独立名称，拒绝点分路径、片段和可能被数据库截断后发生冲突的长名称。</summary>
    /// <param name="name">单个标识符，不带双引号和限定前缀。</param>
    /// <returns>大小写不变的安全标识符。</returns>
    /// <exception cref="ArgumentException">名称不符合受控查询的标识符约束。</exception>
    private static string Identifier(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Encoding.UTF8.GetByteCount(name) > 63 || char.IsDigit(name[0]) ||
            name.Any(value => value != '_' && !char.IsLetterOrDigit(value)))
            throw new ArgumentException("名称限 63 个 UTF-8 字节，仅允许字母、数字、下划线且不能以数字开头。", nameof(name));
        return name;
    }
}

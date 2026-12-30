using System.Globalization;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data.Database;
using ArtsReport.Data.Greenplum;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>多方言受控单表查询草稿，依据集成宿主提供的数据库驱动生成参数化只读 SELECT SQL。</summary>
internal sealed class SqlQueryDraft
{
    /// <summary>获取或设置选中的集成宿主驱动提供程序名称。</summary>
    internal string ProviderName { get; set; } = string.Empty;

    /// <summary>获取或设置驱动对应的数据库种类；自定义驱动可为空。</summary>
    internal DatabaseProviderKind? ProviderKind { get; set; }

    /// <summary>获取或设置当前驱动的显示名称。</summary>
    internal string DialectDisplayName { get; set; } = string.Empty;

    /// <summary>获取或设置是否复用模板中已存在的连接定义。</summary>
    internal bool ReuseExistingConnection { get; set; }

    /// <summary>获取或设置逻辑连接名称。</summary>
    internal string Connection { get; set; } = "MainDb";

    /// <summary>获取或设置可选数据库名称，不保存认证信息。</summary>
    internal string Database { get; set; } = string.Empty;

    /// <summary>获取或设置查询架构名称（如 dbo 或 public）。</summary>
    internal string Schema { get; set; } = string.Empty;

    /// <summary>获取或设置不含架构前缀的表或视图名。</summary>
    internal string Table { get; set; } = "orders";

    /// <summary>获取或设置报表使用的新数据源名称。</summary>
    internal string Source { get; set; } = "Orders";

    /// <summary>获取或设置排序列，空表示不排序。</summary>
    internal string OrderBy { get; set; } = string.Empty;

    /// <summary>获取或设置选定排序列后是否降序排列。</summary>
    internal bool Descending { get; set; }

    /// <summary>获取或设置最多返回行数，范围 1 至 1000。</summary>
    internal int Limit { get; set; } = 100;

    /// <summary>获取按投影顺序排列的可编辑字段列表。</summary>
    internal List<SqlQueryColumnDraft> Columns { get; } =
    [
        new() { Name = "id", Type = "Int64" },
        new() { Name = "buyer", Type = "String" },
    ];

    /// <summary>根据宿主驱动信息更新当前方言与默认架构名。</summary>
    /// <param name="provider">集成宿主提供的驱动描述。</param>
    internal void ApplyProvider(DatabaseProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ProviderName = provider.ProviderName;
        ProviderKind = provider.Kind;
        DialectDisplayName = provider.DisplayName;

        string defaultSchema = ResolveDefaultSchema(provider.ProviderName, provider.Kind);
        if (string.IsNullOrWhiteSpace(Schema)
            || string.Equals(Schema, "dbo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Schema, "public", StringComparison.OrdinalIgnoreCase))
        {
            Schema = defaultSchema;
        }
    }

    /// <summary>校验草稿并生成对应数据库方言的参数化只读 SELECT 查询计划。</summary>
    /// <param name="error">校验失败时返回可直接展示的中文错误说明。</param>
    /// <returns>合法查询计划；校验失败时返回空。</returns>
    internal SqlQueryPlan? Build(out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(ProviderName))
            error = "请先选择集成系统提供的数据库驱动。";
        else if (string.IsNullOrWhiteSpace(Connection))
            error = "请填写逻辑连接名称。";
        else if (string.IsNullOrWhiteSpace(Source))
            error = "请填写数据源名称。";
        else if (string.IsNullOrWhiteSpace(Table))
            error = "请填写表或视图名称。";
        else if (Columns.Count == 0 || !Columns.Any(column => column.Selected))
            error = "请至少选择一个输出列。";
        else if (Columns.Any(column => string.IsNullOrWhiteSpace(column.Name))
                 || Columns.Select(column => column.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Columns.Count)
            error = "列名不能为空或重复。";
        else if (Columns.Any(column => column.NeedsParameter && string.IsNullOrWhiteSpace(column.Parameter)))
            error = "请填写每个比较条件引用的参数名。";
        else if (Limit is < 1 or > 1000)
            error = "返回行数应在 1 到 1000 之间。";
        if (error.Length != 0) return null;

        try
        {
            ValidateIdentifier(Connection, "逻辑连接名");
            ValidateIdentifier(Source, "数据源名");
            ValidateIdentifier(Table, "表名");
            if (!string.IsNullOrWhiteSpace(Database)) ValidateIdentifier(Database, "数据库名");
            if (!string.IsNullOrWhiteSpace(Schema) && ProviderKind != DatabaseProviderKind.Sqlite)
                ValidateIdentifier(Schema, "架构名");
            foreach (SqlQueryColumnDraft column in Columns)
            {
                ValidateIdentifier(column.Name.Trim(), "列名");
                if (!GreenplumQueryBuilder.AllowedTypes.Contains(column.Type, StringComparer.Ordinal))
                    throw new ArgumentException($"不支持的字段类型：{column.Type}。");
                if (column.NeedsParameter)
                {
                    foreach (string part in column.Parameter.Trim().Split('.'))
                        ValidateIdentifier(part, "参数名");
                }
            }
            if (!string.IsNullOrEmpty(OrderBy) && !Columns.Any(column => string.Equals(column.Name.Trim(), OrderBy.Trim(), StringComparison.Ordinal)))
                throw new ArgumentException("排序列必须存在于当前字段列表中。");

            // Greenplum 且填写了数据库和架构时直接委托专用安全构造器，保持单一事实来源。
            if (string.Equals(ProviderName, GreenplumDataSourceResolver.ProviderName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(Database)
                && !string.IsNullOrWhiteSpace(Schema))
            {
                GreenplumQueryBuilder gpBuilder = new(
                    Connection.Trim(),
                    Database.Trim(),
                    Schema.Trim(),
                    Table.Trim(),
                    Columns.ToDictionary(column => column.Name.Trim(), column => column.Type, StringComparer.Ordinal));
                IEnumerable<GreenplumFilter> gpFilters = Columns
                    .Where(column => column.Comparison.HasValue)
                    .Select(column => new GreenplumFilter(
                        column.Name.Trim(),
                        column.Comparison!.Value,
                        column.NeedsParameter ? column.Parameter.Trim() : null));
                GreenplumQuery gpQuery = gpBuilder.Build(
                    Source.Trim(),
                    Columns.Where(column => column.Selected).Select(column => column.Name.Trim()),
                    gpFilters,
                    string.IsNullOrEmpty(OrderBy) ? null : OrderBy.Trim(),
                    !string.IsNullOrEmpty(OrderBy) && Descending,
                    Limit);
                ReportDataSource gpSource = gpQuery.CreateDataSource();
                return new SqlQueryPlan(
                    ProviderName,
                    string.IsNullOrWhiteSpace(DialectDisplayName) ? "Greenplum" : DialectDisplayName,
                    gpQuery.ConnectionName,
                    gpQuery.DatabaseName,
                    gpQuery.SourceName,
                    gpSource.TableName ?? Table.Trim(),
                    gpQuery.CommandText,
                    ReuseExistingConnection,
                    gpSource.Fields,
                    gpSource.Parameters);
            }

            return BuildDialectPlan();
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return null;
        }
    }

    private SqlQueryPlan BuildDialectPlan()
    {
        DatabaseProviderKind? effectiveKind = ProviderKind;
        if (!effectiveKind.HasValue && DatabaseProviderCatalog.TryParse(ProviderName, out DatabaseProviderKind parsed))
            effectiveKind = parsed;

        List<ReportDataField> fields = Columns
            .Where(column => column.Selected)
            .Select(column => new ReportDataField
            {
                Name = column.Name.Trim(),
                DisplayName = column.Name.Trim(),
                DataType = column.Type,
                Enabled = true,
            })
            .ToList();

        List<ReportDataParameter> parameters = [];
        StringBuilder sql = new("SELECT ");
        if (effectiveKind == DatabaseProviderKind.SqlServer)
            sql.Append("TOP (").Append(Limit.ToString(CultureInfo.InvariantCulture)).Append(") ");

        sql.AppendJoin(", ", fields.Select(field => QuoteIdentifier(field.Name, effectiveKind)));
        sql.Append(" FROM ").Append(FormatTableTarget(effectiveKind));

        string paramPrefix = effectiveKind == DatabaseProviderKind.Oracle ? ":p" : "@p";
        bool firstFilter = true;
        foreach (SqlQueryColumnDraft column in Columns.Where(item => item.Comparison.HasValue))
        {
            sql.Append(firstFilter ? " WHERE " : " AND ");
            firstFilter = false;
            AppendFilter(sql, parameters, column, effectiveKind, paramPrefix);
        }

        if (!string.IsNullOrEmpty(OrderBy))
        {
            sql.Append(" ORDER BY ").Append(QuoteIdentifier(OrderBy.Trim(), effectiveKind));
            sql.Append(Descending ? " DESC" : " ASC");
        }

        if (effectiveKind == DatabaseProviderKind.Oracle)
            sql.Append(" FETCH FIRST ").Append(Limit.ToString(CultureInfo.InvariantCulture)).Append(" ROWS ONLY");
        else if (effectiveKind != DatabaseProviderKind.SqlServer)
            sql.Append(" LIMIT ").Append(Limit.ToString(CultureInfo.InvariantCulture));

        string display = string.IsNullOrWhiteSpace(DialectDisplayName)
            ? (effectiveKind.HasValue ? DatabaseProviderCatalog.GetDescriptor(effectiveKind.Value).DisplayName : ProviderName)
            : DialectDisplayName;

        return new SqlQueryPlan(
            ProviderName,
            display,
            Connection.Trim(),
            string.IsNullOrWhiteSpace(Database) ? null : Database.Trim(),
            Source.Trim(),
            Table.Trim(),
            sql.ToString(),
            ReuseExistingConnection,
            fields,
            parameters);
    }

    private string FormatTableTarget(DatabaseProviderKind? kind)
    {
        string quotedTable = QuoteIdentifier(Table.Trim(), kind);
        if (kind == DatabaseProviderKind.Sqlite || string.IsNullOrWhiteSpace(Schema))
            return quotedTable;
        return $"{QuoteIdentifier(Schema.Trim(), kind)}.{quotedTable}";
    }

    private static void AppendFilter(
        StringBuilder sql,
        List<ReportDataParameter> parameters,
        SqlQueryColumnDraft column,
        DatabaseProviderKind? kind,
        string paramPrefix)
    {
        string op = column.Comparison switch
        {
            GreenplumComparison.Equal => "=",
            GreenplumComparison.NotEqual => "<>",
            GreenplumComparison.LessThan => "<",
            GreenplumComparison.LessThanOrEqual => "<=",
            GreenplumComparison.GreaterThan => ">",
            GreenplumComparison.GreaterThanOrEqual => ">=",
            GreenplumComparison.IsNull => "IS NULL",
            GreenplumComparison.IsNotNull => "IS NOT NULL",
            _ => throw new ArgumentException("不支持的筛选比较操作。"),
        };

        sql.Append(QuoteIdentifier(column.Name.Trim(), kind)).Append(' ').Append(op);
        if (!column.NeedsParameter) return;

        string paramName = paramPrefix + parameters.Count.ToString(CultureInfo.InvariantCulture);
        sql.Append(' ').Append(paramName);
        parameters.Add(new ReportDataParameter
        {
            Name = paramName,
            DataType = column.Type,
            Expression = $"[Parameters.{column.Parameter.Trim()}]",
        });
    }

    private static string QuoteIdentifier(string identifier, DatabaseProviderKind? kind) => kind switch
    {
        DatabaseProviderKind.SqlServer => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]",
        DatabaseProviderKind.MySql => $"`{identifier.Replace("`", "``", StringComparison.Ordinal)}`",
        _ => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"",
    };

    private static string ResolveDefaultSchema(string providerName, DatabaseProviderKind? kind)
    {
        if (string.Equals(providerName, GreenplumDataSourceResolver.ProviderName, StringComparison.OrdinalIgnoreCase))
            return "public";
        return kind switch
        {
            DatabaseProviderKind.SqlServer => "dbo",
            DatabaseProviderKind.PostgreSql => "public",
            _ => string.Empty,
        };
    }

    private static void ValidateIdentifier(string value, string label)
    {
        string trimmed = value.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || Encoding.UTF8.GetByteCount(trimmed) > 63
            || char.IsDigit(trimmed[0])
            || trimmed.Any(ch => ch != '_' && !char.IsLetterOrDigit(ch)))
        {
            throw new ArgumentException($"{label}“{trimmed}”格式无效：限字母、数字及下划线，不以数字开头，最多 63 字节。");
        }
    }
}

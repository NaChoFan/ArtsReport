using System.Data;
using ArtsReport.Core;
using ArtsReport.Data.Providers;
using ArtsReport.Integration;
using Microsoft.Data.Sqlite;

namespace Demo.SqlParameters.Data;

/// <summary>让设计器和业务报表共用随程序分发的只读 SQLite 数据库。</summary>
internal static class SalesDatabase
{
    /// <summary>注册 SQLite 驱动，允许设计器读取表结构，并让运行时使用模板中的连接和 SQL。</summary>
    /// <param name="report">按钮事件刚加载的报表。</param>
    /// <exception cref="InvalidDataException">文件指定了外部连接，或缺少示例所需的数据源和参数。</exception>
    internal static void Configure(Report report)
    {
        ValidateTemplate(report.Document);
        report.DatabaseProviders.Register(new SqliteProviderFactory(CreateConnection));
        report.EnableDatabaseConnections = true;
    }

    /// <summary>逐个检查启用源。重新取样前再次校验，防止首次配置后模板中的连接或查询发生变化。</summary>
    /// <param name="document">当前准备设计或输出的订单模板。</param>
    /// <returns>与所有启用查询关联的唯一 Sales 连接。</returns>
    /// <exception cref="InvalidDataException">数据源、订单参数或目标文件不属于本示例。</exception>
    private static ReportDataConnection ValidateTemplate(ReportDocument document)
    {
        if (document.DataConnections is not [{ Name: "Sales", Provider: "SQLiteDataConnection", Enabled: true, ConnectionStringExpression: null or "" }] ||
            document.FindDataSource("Items") is not { Enabled: true } ||
            document.FindParameter("OrderId")?.DataType != "Int32" ||
            document.FindParameter("MinQuantity")?.DataType != "Int32")
        {
            throw new InvalidDataException("请选择包含 Sales 连接、Items 查询和 OrderId、MinQuantity 整数参数的订单模板。");
        }

        // 允许在设计器导入表，再次打开时仍只执行当前示例库上的查询。
        CheckDatabase(document.DataConnections[0].ConnectionString);
        foreach (var source in document.DataSources.Where(s => s.Enabled))
        {
            string sql = source.Query?.Trim().TrimEnd(';') ?? "";
            if (source is not { Kind: ReportDataSourceKind.Sql, ConnectionName: "Sales", IsStoredProcedure: false } ||
                !sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || sql.Contains(';'))
                throw new InvalidDataException("每个数据源只允许使用 Sales 连接执行一条 SELECT 查询。");
        }

        return document.DataConnections[0];
    }

    /// <summary>由已注册的只读驱动按模板参数映射执行各表查询。即使零行也把结果列补入设计器字段列表。</summary>
    /// <param name="report">已配置示例连接并通过 SetParameter 传入订单号和最少数量的报表。</param>
    /// <param name="cancellationToken">取消查询时不提交部分结果。</param>
    /// <returns>本次设计的参数及每表最多 200 行样本，运行时预览和打印仍执行完整查询。</returns>
    internal static async Task<string> CreateDesignerDataAsync(Report report, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = ValidateTemplate(report.Document);
        var preview = new OrderDesignData(report);
        foreach (var source in report.Document.DataSources.Where(source => source.Enabled))
        {
            var result = await report.PreviewSqlQueryAsync(new()
            {
                Provider = connection.Provider,
                ConnectionString = connection.ConnectionString,
                CommandTimeout = connection.CommandTimeout,
                Query = source.Query,
                Parameters = source.Parameters,
                ParameterValues = preview.Parameters,
                MaxRows = 200
            }, cancellationToken);
            preview.AddTable(source.Name, result.Columns.Select(column => new ReportDataField
            {
                Name = column.Name, DataType = column.ClrTypeName
            }), result.Rows);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return preview.ToPreviewJson();
    }

    /// <summary>将模板的相对路径解析到程序目录，拒绝从设计器切换到其他文件。</summary>
    /// <param name="connectionString">来自模板或设计器测试连接窗口的 SQLite 连接串。</param>
    /// <returns>示例库的绝对路径，不依赖启动时的工作目录。</returns>
    /// <exception cref="InvalidDataException">指定的文件不是程序目录下的 sales.db。</exception>
    private static string CheckDatabase(string connectionString)
    {
        string file = new SqliteConnectionStringBuilder(connectionString).DataSource;
        string path = Path.Combine(AppContext.BaseDirectory, "sales.db");
        if (!string.Equals(Path.GetFullPath(file, AppContext.BaseDirectory), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("此示例只允许连接程序目录中的 sales.db。");
        return path;
    }

    /// <summary>为测试连接、读取字段和运行查询创建独立连接，库文件缺失时禁止自动建库。</summary>
    /// <param name="connectionString">模板中的连接串。只采用经检查的文件路径。</param>
    /// <returns>由报表引擎负责打开和释放的只读连接。</returns>
    private static SqliteConnection CreateConnection(string connectionString)
    {
        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = CheckDatabase(connectionString),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        var connection = new SqliteConnection(settings.ToString());
        // 设计器可试运行 SQL，禁止在查询中附加其他数据库文件。
        connection.StateChange += (_, e) =>
        {
            if (e.CurrentState == ConnectionState.Open)
                SQLitePCL.raw.sqlite3_limit(connection.Handle, SQLitePCL.raw.SQLITE_LIMIT_ATTACHED, 0);
        };
        return connection;
    }
}

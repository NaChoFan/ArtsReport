using System.Data;
using System.Data.Common;
using System.IO;
using ArtsReport.Core;
using ArtsReport.Data.Database;
using ArtsReport.Data.Providers;
using Microsoft.Data.Sqlite;

namespace Demo.Warehouse.Reporting;

/// <summary>定义仓库报表可用的只读查询范围，模板没有选择数据库文件或执行自定义命令的权限。</summary>
internal sealed class WarehouseQueries
{
    private const string HeaderSql = "SELECT Number, Title, Date, Partner, Warehouse, Operator, Remark, TotalQuantity, TotalAmount FROM ReportHeader WHERE Number = @Number";
    private const string LinesSql = "SELECT Number, LineNo, Sku, Name, Spec, Unit, Quantity, UnitPrice, Amount FROM ReportLines WHERE Number = @Number ORDER BY LineNo";
    private static readonly SqliteProviderFactory Provider = new(static value => new SqliteConnection(value));
    private readonly string _connectionString;

    /// <summary>在业务端一次配置仓库文件，后续每条查询均使用同一路径的新只读连接。</summary>
    /// <param name="databasePath">业务数据库绝对路径，不作为模板参数或设计器配置返回。</param>
    internal WarehouseQueries(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
    }

    /// <summary>以参数化查询仅获取单据类别，用来选择版式。报表内容仍由引擎在准备时读取。</summary>
    /// <param name="number">单据唯一编号，按原值绑定，不执行字符串插值。</param>
    /// <returns>采购入库返回真，销售出库返回假。</returns>
    /// <exception cref="InvalidOperationException">单号不存在或单据类别尚未支持。</exception>
    internal async Task<bool> IsInboundAsync(string number)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Title FROM ReportHeader WHERE Number = @Number";
        command.Parameters.AddWithValue("@Number", number);
        return await command.ExecuteScalarAsync() switch
        {
            "采购入库单" => true,
            "销售出库单" => false,
            null => throw new InvalidOperationException("找不到指定单号，请刷新单据列表后重试。"),
            _ => throw new InvalidOperationException("当前单据类型暂无对应模板。")
        };
    }

    /// <summary>核对可编辑副本仍使用约定的两个数据源及单号参数，拒绝未知来源或遗漏明细。</summary>
    /// <param name="document">已加载的模板模型，不包括当前单据数据。</param>
    /// <exception cref="InvalidDataException">模板的单号参数、数据源或授权查询已改变。</exception>
    internal static void Validate(ReportDocument document)
    {
        if (document.DataConnections.Count != 1 || !IsWarehouseConnection(document.DataConnections[0]))
        {
            throw new InvalidDataException("模板仅允许引用宿主配置的 Warehouse 连接，请移除额外连接和连接字符串。");
        }

        if (document.DataSources.Count != 2 ||
            document.FindDataSource("Header") is null || document.FindDataSource("Lines") is null ||
            document.FindParameter("Number") is not { DataType: "String" })
        {
            throw new InvalidDataException("单据模板必须保留 Header、Lines 数据源和 Number 参数，请检查或恢复模板。");
        }

        foreach (ReportDataSource source in document.DataSources)
        {
            ValidateSource(source);
        }
    }

    /// <summary>报表准备阶段重新核对调用方提交的查询，只交给引擎一个尚未打开的只读连接。</summary>
    /// <param name="source">引擎准备执行的 SQL 定义。</param>
    /// <param name="connection">模板附带的连接元数据，连接字符串始终由宿主决定。</param>
    /// <returns>由报表引擎负责打开和释放的连接。</returns>
    internal DbConnection OpenConnection(ReportDataSource source, ReportDataConnection? connection)
    {
        if (!IsWarehouseConnection(connection))
        {
            throw new InvalidDataException("数据源没有关联受信任的 Warehouse 连接。");
        }

        ValidateSource(source);
        return Provider.CreateConnection(_connectionString);
    }

    /// <summary>模板只保存数据库类型和连接名，实际连接信息仅来自宿主。</summary>
    /// <param name="connection">引擎按数据源引用解析的模板连接。</param>
    /// <returns>连接指向预期的 SQLite 提供程序且不含独立连接信息时返回真。</returns>
    private static bool IsWarehouseConnection(ReportDataConnection? connection) =>
        connection is { Name: "Warehouse", Enabled: true } &&
        DatabaseProviderCatalog.TryParse(connection.Provider, out DatabaseProviderKind kind) && kind == Provider.Kind &&
        string.IsNullOrEmpty(connection.ConnectionString) && string.IsNullOrEmpty(connection.ConnectionStringExpression);

    /// <summary>逐项核对查询文本和数据参数，避免额外 SQL、存储过程或默认参数改变选定单据范围。</summary>
    /// <param name="source">待验证的模板数据源，必须与宿主的固定查询完全匹配。</param>
    /// <exception cref="InvalidDataException">模板的查询或参数配置超出已授权范围。</exception>
    private static void ValidateSource(ReportDataSource source)
    {
        string? allowedQuery = source.Name switch
        {
            "Header" => HeaderSql,
            "Lines" => LinesSql,
            _ => null
        };

        if (allowedQuery is null || !source.Enabled || source.Kind != ReportDataSourceKind.Sql ||
            source.IsStoredProcedure || !string.IsNullOrEmpty(source.Source) ||
            source.ConnectionName != "Warehouse" || source.Query != allowedQuery ||
            source.Parameters is not [{ Name: "@Number", Expression: "[Parameters.Number]", DataType: "String",
                Direction: ParameterDirection.Input, Size: 0 }])
        {
            throw new InvalidDataException("单据查询不在授权范围。请保留模板原有的只读视图和 @Number 参数，或恢复模板。");
        }
    }
}

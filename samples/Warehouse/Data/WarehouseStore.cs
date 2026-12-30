using System.Globalization;
using System.IO;
using Demo.Warehouse.Models;
using Microsoft.Data.Sqlite;

namespace Demo.Warehouse.Data;

/// <summary>管理单仓库存和已过账单据；每次操作使用独立连接，报表按单号读同一个数据库文件。</summary>
public sealed class WarehouseStore
{
    private readonly string _databasePath;

    /// <summary>记录业务库文件的绝对位置，构造时不创建文件。</summary>
    /// <param name="databasePath">应用配置的 SQLite 文件路径，目录不存在时由初始化步骤创建。</param>
    /// <exception cref="ArgumentException">没有提供有效文件路径。</exception>
    public WarehouseStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = Path.GetFullPath(databasePath);
    }

    /// <summary>首次运行时创建表、报表视图和样例单据。再次启动时保留人工新增的单据和实际库存。</summary>
    /// <exception cref="SqliteException">无法打开数据库或初始化失败；未提交的建表和数据写入全部回滚。</exception>
    public void Initialize() => Initialize(seedDocuments: true);

    /// <summary>打开已有演示库，或在新位置创建仓库。已有文件始终只读核对身份，不做建表、补货或重置。</summary>
    /// <param name="seedDocuments">只对新文件生效；为假时仅录入商品档案，所有库存为零且没有单据。</param>
    /// <exception cref="InvalidDataException">目标是其他应用的数据库或版本与当前演示不符。</exception>
    /// <exception cref="SqliteException">文件格式不正确、无法访问或新库创建失败。</exception>
    public void Initialize(bool seedDocuments)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        if (!File.Exists(_databasePath))
        {
            // 先在目标同目录完整创建，再以不覆盖的方式改名，避免初始化中断留下半个业务库。
            string temporary = $"{_databasePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                CreateDatabase(temporary, seedDocuments);
                File.Move(temporary, _databasePath);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        using var existing = OpenConnection(SqliteOpenMode.ReadOnly);
        using var check = existing.CreateCommand();
        check.CommandText = "SELECT h.Number, l.LineNo FROM ReportHeader h JOIN ReportLines l ON h.Number = l.Number LIMIT 0";
        using var reader = check.ExecuteReader();
    }

    /// <summary>以只读方式校验已存在的数据库身份与报表视图，供连接设置窗口测试。</summary>
    /// <returns>当前数据库的单据数量和明细数量。</returns>
    internal (long Documents, long Lines) Inspect()
    {
        using var connection = OpenConnection(SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM ReportHeader), (SELECT COUNT(*) FROM ReportLines)";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidDataException("无法读取仓储演示视图。");
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>用一次写事务初始化临时数据库，空库保留可选商品，方便首张采购单从零开始入库。</summary>
    /// <param name="temporary">本次创建专用的临时数据库路径。</param>
    /// <param name="seedDocuments">是否同时过账五张示例单据。</param>
    private static void CreateDatabase(string temporary, bool seedDocuments)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = temporary, Mode = SqliteOpenMode.ReadWriteCreate, ForeignKeys = true, Pooling = false
        }.ToString());
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = WarehouseSchema.Create;
        command.ExecuteNonQuery();

        WarehouseSeed.InsertProducts(transaction);
        if (seedDocuments)
        {
            foreach (StockPosting posting in WarehouseSeed.CreateDocuments(DateOnly.FromDateTime(DateTime.Today)))
            {
                WriteDocument(transaction, posting);
            }
        }

        transaction.Commit();
    }

    /// <summary>读取完整的历史单据，最新过账的排在前面，单内明细保持原录入顺序。</summary>
    /// <returns>脱离数据库连接的单据快照，空库时返回空集合。</returns>
    public IReadOnlyList<StockDocument> ListDocuments()
    {
        using var connection = OpenConnection(SqliteOpenMode.ReadOnly);
        return ReadDocuments(connection);
    }

    /// <summary>根据唯一单号取回原始成交快照，重打单据不更新库存。</summary>
    /// <param name="number">允许首尾空格的完整单据号，不进行模糊匹配。</param>
    /// <returns>指定单据及全部商品行。</returns>
    /// <exception cref="ArgumentException">未输入单据号。</exception>
    /// <exception cref="KeyNotFoundException">指定单据号不存在。</exception>
    public StockDocument GetDocument(string number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        using var connection = OpenConnection(SqliteOpenMode.ReadOnly);
        return ReadDocuments(connection, number.Trim()).SingleOrDefault()
            ?? throw new KeyNotFoundException($"找不到单据 {number}。");
    }

    /// <summary>按编码读取商品目录，供录单时选择商品并提示当前可用数量。</summary>
    /// <returns>每个商品一行，参考单价按元返回，库存为零的商品仍可入库。</returns>
    public IReadOnlyList<Product> ListProducts()
    {
        using var connection = OpenConnection(SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Sku, Name, Spec, Unit, Stock, UnitPriceCents FROM Products ORDER BY Sku";
        using var reader = command.ExecuteReader();
        var products = new List<Product>();
        while (reader.Read())
        {
            products.Add(new Product(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetInt32(4), reader.GetInt64(5) / 100m));
        }

        return products;
    }

    /// <summary>提交一张采购入库或销售出库单，所有行和库存余额必须一起成功，失败时全部撤销。</summary>
    /// <param name="inbound">采购入库为真，销售出库为假。</param>
    /// <param name="partner">供应商或客户名称，不能留空。</param>
    /// <param name="operatorName">收货或发货的经办人。</param>
    /// <param name="entries">按录入顺序排列的商品、正整数数量及单价（元）。</param>
    /// <param name="remark">本次收货或发货的备注，随单据保存。</param>
    /// <returns>已完成过账的单据，包含自动生成的唯一单号。</returns>
    /// <exception cref="ArgumentException">单头、数量或价格不合法。</exception>
    /// <exception cref="InvalidOperationException">商品不存在、出库库存不足或入库后超过数量上限。</exception>
    public StockDocument Post(bool inbound, string partner, string operatorName, IReadOnlyList<StockEntry> entries,
        string remark = "")
    {
        ArgumentNullException.ThrowIfNull(entries);
        var posting = new StockPosting(inbound, partner, operatorName, DateOnly.FromDateTime(DateTime.Today),
            remark.Trim(), entries.ToArray());
        using var connection = OpenConnection(SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction();
        string number = WriteDocument(transaction, posting);
        // 在提交前构造返回值。读取失败时不会出现界面显示失败、数据库却已扣库存的情况。
        StockDocument document = ReadDocuments(connection, number, transaction).Single();
        transaction.Commit();
        return document;
    }

    /// <summary>从固定路径打开业务连接，只有初始化允许新建文件，读单不需要写权限。</summary>
    /// <param name="mode">本次业务操作允许的读写范围。</param>
    /// <returns>已启用外键约束的连接，由调用方释放。</returns>
    private SqliteConnection OpenConnection(SqliteOpenMode mode)
    {
        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath, Mode = mode, ForeignKeys = true, Pooling = false
        };
        var connection = new SqliteConnection(settings.ToString());
        try
        {
            connection.Open();
            // 切换数据库路径、替换文件后也要重新检查，不能仅凭扩展名或表名向其他库写入。
            using var command = connection.CreateCommand();
            command.CommandText = WarehouseSchema.CheckIdentity;
            if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 1)
            {
                throw new InvalidDataException("所选文件不是当前版本的仓储演示库，请选择其他文件或新建数据库。");
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>一次读取单头和有序明细，避免列表每张单据发起一次独立查询。</summary>
    /// <param name="connection">当前业务库连接。</param>
    /// <param name="number">限定单号；为空时读取所有已过账单据。</param>
    /// <param name="transaction">写单时传入当前事务以读取尚未提交的新记录。</param>
    /// <returns>按过账流水倒序、明细行号升序组成的单据快照。</returns>
    private static IReadOnlyList<StockDocument> ReadDocuments(
        SqliteConnection connection, string? number = null, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT d.Number, d.Inbound, d.Date, d.Partner, d.Warehouse, d.Operator, d.Remark,
                   l.LineNo, l.Sku, l.Name, l.Spec, l.Unit, l.Quantity, l.UnitPriceCents
            FROM Documents AS d JOIN DocumentLines AS l ON d.Number = l.Number
            WHERE $number IS NULL OR d.Number = $number
            ORDER BY d.Id DESC, l.LineNo
            """;
        command.Parameters.AddWithValue("$number", (object?)number ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var documents = new List<StockDocument>();
        var lines = new List<StockLine>();
        while (reader.Read())
        {
            string current = reader.GetString(0);
            if (documents.Count == 0 || current != documents[^1].Number)
            {
                lines = [];
                documents.Add(new StockDocument(current, reader.GetBoolean(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), reader.GetString(6), lines.AsReadOnly()));
            }

            lines.Add(new StockLine(reader.GetInt32(7), reader.GetString(8), reader.GetString(9), reader.GetString(10),
                reader.GetString(11), reader.GetInt32(12), reader.GetInt64(13) / 100m));
        }

        return documents;
    }

    /// <summary>在同一写事务内分配流水号、写单和变更库存，避免并发提交产生相同单号。</summary>
    /// <param name="transaction">由上层控制提交和回滚的 SQLite 写事务。</param>
    /// <param name="posting">已冻结的单据输入，样例与用户输入采用相同的校验规则。</param>
    /// <returns>带入库或出库前缀、业务日期和流水号的单号。</returns>
    private static string WriteDocument(SqliteTransaction transaction, StockPosting posting)
    {
        posting.Validate();
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(Id), 0) + 1 FROM Documents";
        long next = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        string prefix = posting.Inbound ? "RK" : "CK";
        string number = FormattableString.Invariant($"{prefix}{posting.Date:yyyyMMdd}{next:D4}");
        command.CommandText = """
            INSERT INTO Documents (Id, Number, Inbound, Date, Partner, Warehouse, Operator, Remark)
            VALUES ($id, $number, $inbound, $date, $partner, '华东中心仓', $operator, $remark)
            """;
        command.Parameters.AddWithValue("$id", next);
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$inbound", posting.Inbound);
        command.Parameters.AddWithValue("$date", posting.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$partner", posting.Partner.Trim());
        command.Parameters.AddWithValue("$operator", posting.Operator.Trim());
        command.Parameters.AddWithValue("$remark", posting.Remark);
        command.ExecuteNonQuery();

        for (int i = 0; i < posting.Entries.Count; i++)
        {
            WriteLine(transaction, number, i + 1, posting.Inbound, posting.Entries[i]);
        }

        return number;
    }

    /// <summary>先用条件更新检查最新可用量，再从商品档案复制成交快照，整张单共用一个事务。</summary>
    /// <param name="transaction">当前单据的写事务。</param>
    /// <param name="number">所属单据号。</param>
    /// <param name="lineNo">从 1 开始的单内序号。</param>
    /// <param name="inbound">为真时增加库存，否则扣减。</param>
    /// <param name="entry">已验证的商品、数量及单价。</param>
    /// <exception cref="InvalidOperationException">商品不存在，或当前库存无法满足本行操作。</exception>
    private static void WriteLine(
        SqliteTransaction transaction, string number, int lineNo, bool inbound, StockEntry entry)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        // 同一商品出现多行时，每行都基于上一行扣减后的库存判断是否足够。
        command.CommandText = """
            UPDATE Products SET Stock = Stock + $delta
            WHERE Sku = $sku AND Stock + $delta BETWEEN 0 AND 2147483647
            """;
        command.Parameters.AddWithValue("$sku", entry.Sku.Trim());
        command.Parameters.AddWithValue("$delta", inbound ? entry.Quantity : -entry.Quantity);
        if (command.ExecuteNonQuery() != 1)
        {
            command.CommandText = "SELECT Stock FROM Products WHERE Sku = $sku";
            object? stock = command.ExecuteScalar();
            throw new InvalidOperationException(stock is null
                ? $"第 {lineNo} 行商品 {entry.Sku} 不存在。"
                : inbound ? $"商品 {entry.Sku} 入库后超过数量上限。"
                : $"第 {lineNo} 行商品 {entry.Sku} 库存不足，可用 {stock}，需要 {entry.Quantity}。");
        }

        command.CommandText = """
            INSERT INTO DocumentLines (Number, LineNo, Sku, Name, Spec, Unit, Quantity, UnitPriceCents)
            SELECT $number, $line, Sku, Name, Spec, Unit, $quantity, $price FROM Products WHERE Sku = $sku
            """;
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$line", lineNo);
        command.Parameters.AddWithValue("$quantity", entry.Quantity);
        command.Parameters.AddWithValue("$price", (long)(entry.UnitPrice * 100m));
        command.ExecuteNonQuery();
    }
}

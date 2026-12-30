namespace Demo.Warehouse.Data;

/// <summary>库存演示库的表和只读报表视图。应用负责创建表，设计器只需要认识两个视图。</summary>
internal static class WarehouseSchema
{
    /// <summary>识别本演示创建的数据库和表结构版本，拒绝接管其他应用的 SQLite 文件。</summary>
    internal const string CheckIdentity = """
        SELECT application_id = 0x41525748 AND user_version = 1
        FROM pragma_application_id, pragma_user_version
        """;

    /// <summary>
    /// 仅在首次启动时建表。库存按商品管理，成交明细保留商品描述的快照。
    /// 金额始终按整数分保存、计算，最后将整数部分和两位小数拼成报表需要的文本。
    /// </summary>
    internal const string Create = """
        PRAGMA application_id = 0x41525748;
        PRAGMA user_version = 1;
        CREATE TABLE IF NOT EXISTS Products (
            Sku TEXT PRIMARY KEY NOT NULL,
            Name TEXT NOT NULL,
            Spec TEXT NOT NULL,
            Unit TEXT NOT NULL,
            Stock INTEGER NOT NULL DEFAULT 0 CHECK (Stock BETWEEN 0 AND 2147483647),
            UnitPriceCents INTEGER NOT NULL CHECK (UnitPriceCents > 0)
        );
        CREATE TABLE IF NOT EXISTS Documents (
            Id INTEGER PRIMARY KEY,
            Number TEXT NOT NULL UNIQUE,
            Inbound INTEGER NOT NULL CHECK (Inbound IN (0, 1)),
            Date TEXT NOT NULL,
            Partner TEXT NOT NULL,
            Warehouse TEXT NOT NULL,
            Operator TEXT NOT NULL,
            Remark TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS DocumentLines (
            Number TEXT NOT NULL REFERENCES Documents(Number),
            LineNo INTEGER NOT NULL CHECK (LineNo > 0),
            Sku TEXT NOT NULL REFERENCES Products(Sku),
            Name TEXT NOT NULL,
            Spec TEXT NOT NULL,
            Unit TEXT NOT NULL,
            Quantity INTEGER NOT NULL CHECK (Quantity > 0),
            UnitPriceCents INTEGER NOT NULL CHECK (UnitPriceCents > 0),
            PRIMARY KEY (Number, LineNo)
        );
        CREATE VIEW IF NOT EXISTS ReportHeader AS
        SELECT d.Number,
               CASE WHEN d.Inbound = 1 THEN '采购入库单' ELSE '销售出库单' END AS Title,
               d.Date, d.Partner, d.Warehouse, d.Operator, d.Remark,
               SUM(l.Quantity) AS TotalQuantity,
               printf('%lld.%02d', SUM(l.Quantity * l.UnitPriceCents) / 100,
                      SUM(l.Quantity * l.UnitPriceCents) % 100) AS TotalAmount
        FROM Documents AS d JOIN DocumentLines AS l ON l.Number = d.Number
        GROUP BY d.Number;
        CREATE VIEW IF NOT EXISTS ReportLines AS
        SELECT Number, LineNo, Sku, Name, Spec, Unit, Quantity,
               printf('%lld.%02d', UnitPriceCents / 100, UnitPriceCents % 100) AS UnitPrice,
               printf('%lld.%02d', Quantity * UnitPriceCents / 100, Quantity * UnitPriceCents % 100) AS Amount
        FROM DocumentLines;
        """;
}

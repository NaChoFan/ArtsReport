using System.Globalization;
using System.IO;
using System.Text.Json;
using ArtsReport.Data;
using Demo.Warehouse.Models;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Warehouse.Reporting;

/// <summary>将业务对象投影为与 SQLite 视图同名、同精度的两张表，设计与实际输出共享字段定义。</summary>
internal static class WarehouseSnapshot
{
    /// <summary>完整覆盖模板的两个查询源，不执行 SQL，也不对业务对象做额外属性遍历。</summary>
    /// <param name="report">已加载单据模板的本次报表实例。</param>
    /// <param name="document">业务系统查询到的单据及其明细。</param>
    internal static void Bind(Report report, StockDocument document)
    {
        report.RegisterJsonData("Header", JsonSerializer.Serialize(Header(document)));
        report.RegisterJsonData("Lines", JsonSerializer.Serialize(Lines(document)));
    }

    /// <summary>按业务端选择生成两张临时表。单号只作为本次 F5 预览参数，不写入模板。</summary>
    /// <param name="report">已加载并设置 Number 的报表，查询时复用其授权的只读连接工厂。</param>
    /// <param name="snapshot">模拟单据。为空时按 Number 执行模板 SQL，不读取工作台缓存。</param>
    /// <returns>仅含本次设计所需的单号、单头和明细的版本 1 JSON。</returns>
    /// <exception cref="InvalidDataException">单号、连接工厂或模板查询不符合仓库约定。</exception>
    internal static async Task<string> PreviewAsync(Report report, StockDocument? snapshot)
    {
        if (report.GetParameterValue("Number") is not string number || string.IsNullOrWhiteSpace(number) ||
            (snapshot is not null && snapshot.Number != number))
            throw new InvalidDataException("请为设计预览指定与单据一致的 Number 参数。");

        object dataSources = snapshot is null
            ? await QueryAsync(report, number)
            : new { Header = Header(snapshot), Lines = Lines(snapshot) };
        return JsonSerializer.Serialize(new { version = 1, parameters = new { Number = number }, dataSources });
    }

    /// <summary>用报表数据服务绑定模板的 @Number，按源名保留两条查询返回的全部字段及行序。</summary>
    /// <param name="report">单据模板和宿主连接工厂所属的本次报表。</param>
    /// <param name="number">从运行时参数取得的模拟单号。</param>
    /// <returns>以 Header 和 Lines 为键的查询结果，供临时预览序列化。</returns>
    /// <exception cref="InvalidDataException">未授权查询，或单据在打开设计器前已失效。</exception>
    private static async Task<object> QueryAsync(Report report, string number)
    {
        // 解析器可读取多种来源，先逐项校验模板，再将唯一获准的逻辑连接交给只读工厂。
        WarehouseQueries.Validate(report.Document);
        var factory = report.CreateDbConnection ?? throw new InvalidDataException("设计预览缺少仓库只读连接。");
        var connection = report.Document.DataConnections.Single();
        var options = new ReportDataResolveOptions { CreateDbConnection = source => factory(source, connection) };
        options.Parameters.Set("Number", number);
        var data = await new ReportDataService().ResolveAsync(report.Document, options);
        if (data.Tables.Any(table => table.Rows.Count == 0))
            throw new InvalidDataException("当前单据缺少单头或明细，请刷新单据列表后重试。");

        return data.Tables.ToDictionary(table => table.Name,
            table => table.Rows.Select(row => row.FieldNames.ToDictionary(name => name, row.Get)));
    }

    /// <summary>构建单行表头，排除业务对象中嵌套的明细集合。金额与报表视图一致，固定两位小数。</summary>
    /// <param name="document">当前单据。</param>
    /// <returns>供表头带和合计带复用的单行数据。</returns>
    private static object[] Header(StockDocument document) =>
    [
        new
        {
            document.Number, document.Title, document.Date, document.Partner, document.Warehouse,
            document.Operator, document.Remark, document.TotalQuantity,
            TotalAmount = document.TotalAmount.ToString("F2", CultureInfo.InvariantCulture)
        }
    ];

    /// <summary>保留业务单据明细的行号顺序及独立的商品快照，不依赖当前商品档案价格。</summary>
    /// <param name="document">当前单据及其明细行。</param>
    /// <returns>与明细视图字段对应的序列，单价及金额使用元为单位。</returns>
    private static IEnumerable<object> Lines(StockDocument document) =>
        document.Lines.OrderBy(line => line.LineNo).Select(line => new
        {
            document.Number, line.LineNo, line.Sku, line.Name, line.Spec, line.Unit, line.Quantity,
            UnitPrice = line.UnitPrice.ToString("F2", CultureInfo.InvariantCulture),
            Amount = line.Amount.ToString("F2", CultureInfo.InvariantCulture)
        });
}

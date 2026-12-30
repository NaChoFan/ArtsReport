using System.Data;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration;

namespace Demo.SqlParameters.Data;

/// <summary>把宿主提供的表或查询结果交给设计器。字段进入数据字典，行和模拟参数仅供本次 F5 使用。</summary>
internal sealed class OrderDesignData
{
    private readonly Report _report;
    private readonly Dictionary<string, IEnumerable<Dictionary<string, object?>>> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReportDataField[]> _fields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>只传递模板声明的两个订单条件，避免把宿主的其他运行参数带入设计器。</summary>
    /// <param name="report">已加载模板并设置本次模拟参数的报表，仍由调用方持有。</param>
    internal OrderDesignData(Report report)
    {
        _report = report;
        Parameters = new[] { "OrderId", "MinQuantity" }
            .Where(name => report.Document.FindParameter(name) is not null)
            .ToDictionary(name => name, report.GetParameterValue, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>查询和版式预览共用的参数快照。键为报表参数名，不带 SQL 占位符前缀。</summary>
    internal IReadOnlyDictionary<string, object?> Parameters { get; }

    /// <summary>按模板内部源名投影模拟数据集。已有模板只读取启用表，空白模板可直接从数据集建立字典。</summary>
    /// <param name="report">设计用的独立报表实例，无需配置数据库。</param>
    /// <param name="data">明确允许在设计器展示的模拟表和列，调用后可释放。</param>
    /// <returns>版本 1 临时预览 JSON，不会注册运行时行或执行模板查询。</returns>
    /// <exception cref="InvalidDataException">缺少启用源对应的模拟表，或表名有歧义。</exception>
    internal static string FromDataSet(Report report, DataSet data)
    {
        var preview = new OrderDesignData(report);
        var sources = report.Document.DataSources;
        foreach (DataTable table in data.Tables)
        {
            if (sources.Count != 0 && !sources.Any(source => source.Enabled &&
                string.Equals(source.Name, table.TableName, StringComparison.OrdinalIgnoreCase))) continue;

            var columns = table.Columns.Cast<DataColumn>().ToArray();
            preview.AddTable(table.TableName, columns.Select(column => new ReportDataField
            {
                Name = column.ColumnName, DataType = column.DataType.FullName ?? column.DataType.Name
            }), table.AsEnumerable().Where(row => row.RowState != DataRowState.Deleted)
                .Select(row => columns.ToDictionary(column => column.ColumnName,
                    column => row.IsNull(column) ? null : row[column], StringComparer.OrdinalIgnoreCase)));
        }

        return preview.ToPreviewJson();
    }

    /// <summary>暂存列与行，全部数据源取数成功后才补齐模板字段。零行时仍保留列信息。</summary>
    /// <param name="name">数据字典中的内部名称。</param>
    /// <param name="fields">宿主表列或数据库返回的列定义。</param>
    /// <param name="rows">本次样本行，数据库空值映射为 null。</param>
    internal void AddTable(string name, IEnumerable<ReportDataField> fields, IEnumerable<Dictionary<string, object?>> rows)
    {
        if (!_rows.TryAdd(name, rows)) throw new InvalidDataException($"设计数据表名重复：{name}。");
        _fields.Add(name, fields.ToArray());
    }

    /// <summary>检查整组数据覆盖范围，增补可拖放的字段，同时保留原有显示名、类型、查询与参数映射。</summary>
    /// <returns>只包含行和参数的预览正文，供 SetDesignerPreviewDataAsync 校验和使用。</returns>
    /// <exception cref="InvalidDataException">启用源缺表时拒绝设计取数，不回退到数据库。</exception>
    internal string ToPreviewJson()
    {
        foreach (var source in _report.Document.DataSources.Where(source => source.Enabled))
        {
            if (!_rows.ContainsKey(source.Name))
                throw new InvalidDataException($"请为数据源 {source.Name} 提供同名模拟表，或选择按参数执行 SQL。");
        }

        string json = JsonSerializer.Serialize(new { version = 1, dataSources = _rows, parameters = Parameters });
        foreach (var (name, fields) in _fields)
            _report.RegisterDataSchema(name, fields).Enabled = true;
        return json;
    }
}

using ArtsReport.Core;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>脚本会话首次绑定数据时传递的内存表和输出参数，不携带数据库连接或查询委托。</summary>
internal sealed class ScriptTableSnapshot
{
    /// <summary>数据表的内部名称，关系导航和 Context.TryGetTable 均按此名称查询。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>按查询结果顺序保存字段快照，保留零行表和不规则字段。</summary>
    public Dictionary<string, ScriptValue>[] Rows { get; set; } = [];

    /// <summary>查询完成后可见的输出参数，不作为模板参数回写。</summary>
    public Dictionary<string, ScriptValue> OutputParameters { get; set; } = [];

    /// <summary>复制已解析的内存表，使脚本进程不必重新访问业务数据源。</summary>
    /// <param name="table">当前报表使用的运行表。</param>
    /// <returns>含行及输出参数的独立快照。</returns>
    internal static ScriptTableSnapshot Capture(ReportDataTable table) => new()
    {
        Name = table.Name,
        Rows = table.Rows.Select(CaptureRow).ToArray(),
        OutputParameters = table.OutputParameters.ToDictionary(pair => pair.Key, pair => ScriptValue.From(pair.Value))
    };

    /// <summary>恢复当前进程中的内存表，使用原有数据模型的不区分大小写查找规则。</summary>
    /// <returns>脚本可通过名称读取的运行表副本。</returns>
    internal ReportDataTable Restore()
    {
        var table = new ReportDataTable(Name, Rows.Select(RestoreRow));
        foreach (var pair in OutputParameters) table.OutputParameters.Add(pair.Key, pair.Value.ToObject());
        return table;
    }

    /// <summary>复制当前行的实际字段，供表、页尾和分组快照共用。</summary>
    /// <param name="row">当前可见的运行时行。</param>
    /// <returns>保留字段原始名称和 CLR 类型的值集合。</returns>
    internal static Dictionary<string, ScriptValue> CaptureRow(ReportDataRow row)
        => row.FieldNames.ToDictionary(name => name, name => ScriptValue.From(row.Get(name)));

    /// <summary>将字段逐个恢复到新的业务行中，保留显式空字段。</summary>
    /// <param name="fields">按字段名索引的快照。</param>
    /// <returns>支持不区分大小写查找的报表数据行。</returns>
    internal static ReportDataRow RestoreRow(Dictionary<string, ScriptValue> fields)
    {
        var row = new ReportDataRow();
        foreach (var pair in fields) row.Set(pair.Key, pair.Value.ToObject());
        return row;
    }
}

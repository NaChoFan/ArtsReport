using ArtsReport.Data.Greenplum;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>单表查询编辑草稿。生成预览和提交时使用同一套字段、参数及排序校验。</summary>
internal sealed class GreenplumQueryDraft
{
    /// <summary>获取或设置新的逻辑连接名称。</summary>
    internal string Connection { get; set; } = "Warehouse";

    /// <summary>获取或设置设计期数据库名称，不保存认证信息。</summary>
    internal string Database { get; set; } = "warehouse";

    /// <summary>获取或设置查询架构名称。</summary>
    internal string Schema { get; set; } = "public";

    /// <summary>获取或设置不含架构前缀的表名。</summary>
    internal string Table { get; set; } = "orders";

    /// <summary>获取或设置报表使用的新数据源名。</summary>
    internal string Source { get; set; } = "Orders";

    /// <summary>获取或设置排序列，空表示不排序。</summary>
    internal string OrderBy { get; set; } = "";

    /// <summary>获取或设置选定排序列后是否降序排列。</summary>
    internal bool Descending { get; set; }

    /// <summary>获取或设置最多返回的行数，设计器限制 1 至 1000。</summary>
    internal int Limit { get; set; } = 100;

    /// <summary>获取按投影顺序排列的可编辑字段。</summary>
    internal List<GreenplumColumnDraft> Columns { get; } =
    [
        new() { Name = "id", Type = "Int64" },
        new() { Name = "buyer" },
    ];

    /// <summary>用设计期元数据构造参数化 SQL，不打开连接。服务端仍须独立批准生成的查询。</summary>
    /// <param name="error">字段不合法时可直接展示的修正提示。</param>
    /// <returns>有效查询计划，输入有误时为空。</returns>
    internal GreenplumQuery? Build(out string error)
    {
        error = "";
        if (Columns.Count == 0 || !Columns.Any(c => c.Selected)) error = "请至少选择一个输出列。";
        else if (Columns.Any(c => string.IsNullOrWhiteSpace(c.Name)) ||
                 Columns.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Columns.Count)
            error = "列名不能为空或重复。";
        else if (Columns.Any(c => c.NeedsParameter && string.IsNullOrWhiteSpace(c.Parameter)))
            error = "请填写每个比较条件引用的参数名。";
        else if (Limit is < 1 or > 1000) error = "返回行数应在 1 到 1000 之间。";
        if (error.Length != 0) return null;

        try
        {
            var builder = new GreenplumQueryBuilder(Connection, Database, Schema, Table, Columns.ToDictionary(c => c.Name, c => c.Type));
            var filters = Columns.Where(c => c.Comparison.HasValue)
                .Select(c => new GreenplumFilter(c.Name, c.Comparison!.Value, c.NeedsParameter ? c.Parameter : null));
            return builder.Build(Source, Columns.Where(c => c.Selected).Select(c => c.Name), filters,
                OrderBy.Length == 0 ? null : OrderBy, OrderBy.Length > 0 && Descending, Limit);
        }
        catch (ArgumentException)
        {
            error = "请核对名称、类型和排序列。名称限字母、数字及下划线，不以数字开头，每段最多 63 字节。";
            return null;
        }
    }
}

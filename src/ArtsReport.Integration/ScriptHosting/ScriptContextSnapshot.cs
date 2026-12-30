using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>单次脚本调用可见的执行上下文。整表按会话绑定，位置和汇总按调用更新。</summary>
internal sealed class ScriptContextSnapshot
{
    /// <summary>当前生效的模板默认值和运行时参数，含显式空值。</summary>
    public Dictionary<string, ScriptValue> Parameters { get; set; } = [];

    /// <summary>切换上下文时传递全部表。空数组表示无表，空引用表示继续使用上一次绑定的表。</summary>
    public ScriptTableSnapshot[]? Tables { get; set; }

    /// <summary>本次表达式可见的字段，可含首次传表后产生的计算列。没有当前行时为空。</summary>
    public Dictionary<string, ScriptValue>? CurrentRow { get; set; }

    /// <summary>活动数据源的内部名称，没有当前数据源时为空。</summary>
    public string? CurrentDataSourceName { get; set; }

    /// <summary>当前上下文是否正在使用布局阶段的父表导航器，委托由脚本端自行重建。</summary>
    public bool ResolveRelations { get; set; }

    /// <summary>本次报表共享的执行时间，不能在脚本进程中按当前时钟重新取值。</summary>
    public DateTime ReportDate { get; set; }

    /// <summary>当前逻辑页码，从一开始，可随分组重置。</summary>
    public int CurrentPageNumber { get; set; }

    /// <summary>当前物理页码，从一开始，不随分组重置。</summary>
    public int AbsolutePageNumber { get; set; }

    /// <summary>当前分页遍次已确定的总页数。</summary>
    public int TotalPages { get; set; }

    /// <summary>当前是否为双遍渲染的初次统计。</summary>
    public bool IsFirstPass { get; set; }

    /// <summary>当前是否为输出最终结果的渲染遍次。</summary>
    public bool IsFinalPass { get; set; }

    /// <summary>仅在布局尾带时存在的各数据源页末记录。</summary>
    public Dictionary<string, Dictionary<string, ScriptValue>>? FooterRows { get; set; }

    /// <summary>分组尾部可见的明细行，未进入该范围时为空。</summary>
    public Dictionary<string, ScriptValue>[]? CurrentGroupRows { get; set; }

    /// <summary>当前交叉表正文的坐标与聚合值，普通表达式中为空。</summary>
    public MatrixCellExecutionContext? CurrentMatrixCell { get; set; }

    /// <summary>当前页和分组有效的汇总项，按本轮完整替换以清除过期值。</summary>
    public Dictionary<string, ScriptValue> Totals { get; set; } = [];

    /// <summary>捕获当前求值位置及本次脚本可见的数据，不转交数据库访问能力。</summary>
    /// <param name="context">布局或宿主在此调用点绑定的运行上下文。</param>
    /// <param name="includeTables">首次绑定或切换上下文时为真，后续逐行求值只传入变化的范围。</param>
    /// <returns>可经源生成 JSON 跨进程发送的值快照。</returns>
    internal static ScriptContextSnapshot Capture(ReportExecutionContext context, bool includeTables) => new()
    {
        Parameters = ScriptValue.FromParameters(context.Parameters),
        Tables = includeTables ? context.Tables.Select(ScriptTableSnapshot.Capture).ToArray() : null,
        CurrentRow = context.CurrentRow is null ? null : ScriptTableSnapshot.CaptureRow(context.CurrentRow),
        CurrentDataSourceName = context.CurrentDataSourceName,
        ResolveRelations = context.ResolveRelatedFieldValue is not null,
        ReportDate = context.ReportDate,
        CurrentPageNumber = context.CurrentPageNumber,
        AbsolutePageNumber = context.AbsolutePageNumber,
        TotalPages = context.TotalPages,
        IsFirstPass = context.IsFirstPass,
        IsFinalPass = context.IsFinalPass,
        FooterRows = context.FooterRows?.ToDictionary(pair => pair.Key, pair => ScriptTableSnapshot.CaptureRow(pair.Value)),
        CurrentGroupRows = context.CurrentGroupRows?.Select(ScriptTableSnapshot.CaptureRow).ToArray(),
        CurrentMatrixCell = context.CurrentMatrixCell,
        Totals = context.TotalValues.ToDictionary(pair => pair.Key, pair => ScriptValue.From(pair.Value))
    };

    /// <summary>在脚本端恢复上下文。同一批数据复用内存表和父表索引，逐项覆盖当前页、行与分组，避免跨调用读到旧值。</summary>
    /// <param name="previous">同一会话前一次恢复的上下文，首次调用可为空。</param>
    /// <param name="document">当前已获授权的模板，仅用于重建父表关系导航。</param>
    /// <returns>已绑定本次求值位置的脚本上下文，切换表时总是返回新实例。</returns>
    internal ReportExecutionContext Restore(ReportExecutionContext? previous, ReportDocument document)
    {
        ReportExecutionContext context = Tables is null && previous is not null ? previous : new();
        if (Tables is not null)
        {
            foreach (ScriptTableSnapshot table in Tables) context.SetTable(table.Restore());
        }
        // 同一次布局重复使用父表索引。离开布局后清除导航委托，避免空闲方法读取上一批数据。
        if (ResolveRelations) context.ResolveRelatedFieldValue ??= new ReportRelationNavigator(context, document.DataRelations).Resolve;
        else context.ResolveRelatedFieldValue = null;

        // 即使上一帧没有参数，脚本也可能自行添加键。仅当两侧都为空才保留已有的空参数对象。
        if (Parameters.Count != 0 || context.Parameters.Names.Any())
        {
            context.Parameters = new ReportParameterBag();
            foreach (var pair in Parameters) context.Parameters.Set(pair.Key, pair.Value.ToObject());
        }
        context.ClearTotals();
        foreach (var pair in Totals) context.SetTotalValue(pair.Key, pair.Value.ToObject());
        context.CurrentRow = CurrentRow is null ? null : ScriptTableSnapshot.RestoreRow(CurrentRow);
        context.CurrentDataSourceName = CurrentDataSourceName;
        context.ReportDate = ReportDate;
        context.CurrentPageNumber = CurrentPageNumber;
        context.AbsolutePageNumber = AbsolutePageNumber;
        context.TotalPages = TotalPages;
        context.IsFirstPass = IsFirstPass;
        context.IsFinalPass = IsFinalPass;
        context.FooterRows = FooterRows?.ToDictionary(pair => pair.Key, pair => ScriptTableSnapshot.RestoreRow(pair.Value), StringComparer.OrdinalIgnoreCase);
        context.CurrentGroupRows = CurrentGroupRows?.Select(ScriptTableSnapshot.RestoreRow).ToArray();
        context.CurrentMatrixCell = CurrentMatrixCell;
        return context;
    }
}

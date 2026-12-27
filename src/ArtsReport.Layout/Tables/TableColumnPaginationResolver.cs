using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>普通表列组的唯一快照入口；消除嵌套保留声明并校验边界，不改写源模板。</summary>
internal static class TableColumnPaginationResolver
{
    /// <summary>按实际逻辑列数补齐指令；未声明的列使用无指令默认值，重复区与明细区不可被同组跨越。</summary>
    internal static List<TableLayoutColumn> Resolve(IReadOnlyList<TableColumn> definitions, int count, int headers, CancellationToken cancellationToken)
    {
        List<TableLayoutColumn> result = [];
        int keepEnd = -1;
        for (int index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TableColumn? column = index < definitions.Count ? definitions[index] : null;
            int declared = column?.KeepColumns ?? 0;
            bool pageBreak = column?.PageBreak ?? false;
            if (declared < 0) throw new ReportLayoutException($"第{index + 1}列KeepColumns必须为非负整数。");
            int keep = index > keepEnd ? declared : 0;
            if (keep > count - index) throw new ReportLayoutException($"第{index + 1}列KeepColumns超出剩余列数，当前不支持原生越界组的单列降级。");
            if (index < headers && ((index > 0 && pageBreak) || keep > headers - index))
                throw new ReportLayoutException($"第{index + 1}列分页指令切开固定重复列或跨越重复区与明细边界。");
            if (pageBreak && index <= keepEnd)
                throw new ReportLayoutException($"第{index + 1}列PageBreak与KeepColumns保留组冲突，当前不能切开列组。");
            if (keep > 1) keepEnd = index + keep - 1;
            result.Add(new() { PageBreak = pageBreak, KeepColumns = keep });
        }
        return result;
    }
}

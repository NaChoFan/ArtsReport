using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>为当前设计页记录需要补行的直接子带。补行发生在每轮数据遍历之后，既不复制末行数据，也不进入数据行汇总。</summary>
internal sealed class BandRowCompletion
{
    private readonly Dictionary<ReportBand, List<ReportBand>> _children = [];
    private readonly ReportPage _page;
    private int _remaining = 100_000;

    /// <summary>按真实的父带对象建立补行规则，拒绝歧义挂接和异常补行配置。</summary>
    /// <param name="page">本次布局的设计页，不跨页匹配同名数据带。</param>
    internal BandRowCompletion(ReportPage page)
    {
        _page = page;
        foreach (var child in page.Bands.Where(item => item.Kind == ReportBandKind.Child && item.CompleteToNRows != 0))
        {
            if (child.CompleteToNRows is < 0 or > ReportBand.MaximumCompletionRows || child.PrintIfDataBandEmpty)
                throw new ReportLayoutException($"子带 {child.Name} 的补行目标应为 1 至 {ReportBand.MaximumCompletionRows}，且不可与空集提示同时使用。");
            var owners = page.Bands.Where(item => item.Kind == ReportBandKind.Data &&
                ReportBandExpressionReferences.IsChildOf(child, item)).Take(2).ToArray();
            if (owners is not [var owner]) throw new ReportLayoutException($"补行子带 {child.Name} 必须直接归属唯一的数据带。");
            if (!_children.TryGetValue(owner, out var list)) _children[owner] = list = [];
            list.Add(child);
        }
    }

    /// <summary>在表尾前追加差额。每个明细表分别从该主记录的实际行数起算，跨页后继续原序号。</summary>
    /// <param name="plans">所属数据带当前的布局计划。</param>
    /// <param name="owner">已经完成一轮遍历的数据带。</param>
    /// <param name="printed">实际输出的行数，含用户主动选择的空源占位行。</param>
    internal void Append(List<BandLayoutPlan> plans, ReportBand owner, int printed)
    {
        if (!_children.TryGetValue(owner, out var children)) return;
        foreach (var child in children)
        {
            if (child.CompleteToNRows <= printed) continue;
            int needed = child.CompleteToNRows - printed;
            if (needed > _remaining)
                throw new ReportLayoutException($"子带 {child.Name} 的累计补行数超过单个设计页的 100000 行上限。");
            _remaining -= needed;
            for (int number = printed + 1; number <= child.CompleteToNRows; number++)
            {
                ReportDataRow blank = new();
                plans.Add(new BandLayoutPlan { Band = child, DataRow = blank, RowOwnerBand = owner, RowNumbers = (number, number) });
                BandLayoutPlanner.AddChildBandPlans(plans, _page, child, blank, owner: owner);
            }
        }
    }
}

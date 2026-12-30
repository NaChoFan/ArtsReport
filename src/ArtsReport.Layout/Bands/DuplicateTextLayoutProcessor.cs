using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 在布局 Band 真正写入物理页时处理 TextObject.Duplicates，确保分页和分栏决策完成后才修改输出对象。
/// </summary>
internal sealed class DuplicateTextLayoutProcessor
{
    private readonly Dictionary<string, DuplicateRun> _runs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DuplicateDecision> _currentDecisions = new(StringComparer.OrdinalIgnoreCase);
    private ReportLayoutPage? _page;
    private string? _bandName;
    private object? _sequenceIdentity;

    /// <summary>处理即将加入页面的 Band；同一 sequenceIdentity 的后续分段复用首段决策。</summary>
    public void Process(ReportLayoutPage page, ReportBand sourceBand, LayoutBand layoutBand, object? sequenceIdentity)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(sourceBand);
        ArgumentNullException.ThrowIfNull(layoutBand);

        if (sourceBand.Kind != ReportBandKind.Data)
        {
            Reset();
            return;
        }

        object effectiveIdentity = sequenceIdentity ?? layoutBand;
        if (!ReferenceEquals(_page, page) || !string.Equals(_bandName, sourceBand.Name, StringComparison.OrdinalIgnoreCase))
        {
            Reset();
            _page = page;
            _bandName = sourceBand.Name;
        }

        if (ReferenceEquals(_sequenceIdentity, effectiveIdentity))
        {
            ApplyContinuationDecisions(layoutBand);
            return;
        }

        _sequenceIdentity = effectiveIdentity;
        _currentDecisions.Clear();
        foreach (TextObject source in sourceBand.Components.OfType<TextObject>().Where(text => text.Duplicates != TextDuplicateMode.Show))
        {
            LayoutComponent? current = FindTextComponent(layoutBand, source.Name);
            if (current?.Content is not TextLayoutContent content) continue;

            DuplicateDecision decision = DuplicateDecision.Show;
            if (_runs.TryGetValue(source.Name, out DuplicateRun? run)
                && string.Equals(run.Text, content.Text, StringComparison.Ordinal))
            {
                decision = source.Duplicates switch
                {
                    TextDuplicateMode.Hide => DuplicateDecision.Hide,
                    TextDuplicateMode.Clear => DuplicateDecision.Clear,
                    TextDuplicateMode.Merge when IsSameVerticalColumn(run.MergeTarget, current) => DuplicateDecision.Merge,
                    _ => DuplicateDecision.Show,
                };
                ApplyDecision(current, decision);
                if (decision == DuplicateDecision.Merge)
                {
                    // 合并对象沿用首条记录的样式和文字，只扩展其底边；当前重复实例不再绘制。
                    run.MergeTarget.IsMergedDuplicate = true;
                    run.MergeTarget.Bounds = run.MergeTarget.Bounds with
                    {
                        Height = Math.Max(run.MergeTarget.Bounds.Height, current.Bounds.Bottom - run.MergeTarget.Bounds.Top),
                    };
                }
                else if (source.Duplicates == TextDuplicateMode.Merge)
                {
                    // 横向分栏中的下一条记录不是纵向相邻对象，从当前位置重新建立可合并序列。
                    _runs[source.Name] = new DuplicateRun(content.Text, current);
                }
            }
            else
            {
                _runs[source.Name] = new DuplicateRun(content.Text, current);
            }

            _currentDecisions[source.Name] = decision;
        }
    }

    /// <summary>把同一逻辑记录在 Band 拆分页中的首段决定应用到后续段。</summary>
    private void ApplyContinuationDecisions(LayoutBand layoutBand)
    {
        foreach ((string sourceName, DuplicateDecision decision) in _currentDecisions)
        {
            LayoutComponent? component = FindTextComponent(layoutBand, sourceName);
            if (component is not null) ApplyDecision(component, decision);
        }
    }

    /// <summary>应用当前重复值决定；Merge 的当前实例与 Hide 一样不参与渲染。</summary>
    private static void ApplyDecision(LayoutComponent component, DuplicateDecision decision)
    {
        if (decision is DuplicateDecision.Hide or DuplicateDecision.Merge)
        {
            component.IsVisible = false;
        }
        else if (decision == DuplicateDecision.Clear && component.Content is TextLayoutContent content)
        {
            content.Text = string.Empty;
            content.NumericValue = null;
            content.DateTimeValue = null;
            content.TimeSpanValue = null;
            content.PreserveText = true;
            foreach (CellularTextLayoutCell cell in content.Cells) cell.Text = string.Empty;
        }
    }

    private static LayoutComponent? FindTextComponent(LayoutBand band, string sourceName) => band.Components.FirstOrDefault(component =>
        component.Content is TextLayoutContent && string.Equals(component.SourceName, sourceName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Duplicates.Merge 只纵向合并同一物理栏，不能跨到横向分栏。</summary>
    private static bool IsSameVerticalColumn(LayoutComponent previous, LayoutComponent current) =>
        Math.Abs(previous.Bounds.Left - current.Bounds.Left) < .0001
        && Math.Abs(previous.Bounds.Width - current.Bounds.Width) < .0001
        && current.Bounds.Top >= previous.Bounds.Top;

    private void Reset()
    {
        _runs.Clear();
        _currentDecisions.Clear();
        _page = null;
        _bandName = null;
        _sequenceIdentity = null;
    }

    private sealed record DuplicateRun(string Text, LayoutComponent MergeTarget);

    private enum DuplicateDecision
    {
        Show,
        Hide,
        Clear,
        Merge,
    }
}

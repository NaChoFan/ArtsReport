using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>提供设计器组件图层调整和重叠对象循环选择能力。</summary>
public sealed partial class DesignerState
{
    /// <summary>调整选中组件的图层顺序，多选组件之间保持原有相对顺序。</summary>
    public void ChangeSelectedComponentLayer(ComponentLayerOperation operation)
    {
        if (SelectedBand is null || _selectedComponents.Count == 0) return;
        IList<ReportComponent>? components = SelectedComponent is null ? null : GetOwnerComponents(SelectedComponent);
        if (components is null) return;
        CaptureEditSnapshot();
        HashSet<ReportComponent> selected = _selectedComponents.Where(components.Contains).ToHashSet();
        switch (operation)
        {
            case ComponentLayerOperation.BringToFront:
                RebuildLayerOrder(components, components.Where(component => !selected.Contains(component)).Concat(components.Where(selected.Contains)));
                break;
            case ComponentLayerOperation.SendToBack:
                RebuildLayerOrder(components, components.Where(selected.Contains).Concat(components.Where(component => !selected.Contains(component))));
                break;
            case ComponentLayerOperation.BringForward:
                for (int index = components.Count - 2; index >= 0; index--)
                {
                    if (selected.Contains(components[index]) && !selected.Contains(components[index + 1]))
                        (components[index], components[index + 1]) = (components[index + 1], components[index]);
                }
                break;
            case ComponentLayerOperation.SendBackward:
                for (int index = 1; index < components.Count; index++)
                {
                    if (selected.Contains(components[index]) && !selected.Contains(components[index - 1]))
                        (components[index], components[index - 1]) = (components[index - 1], components[index]);
                }
                break;
            default: throw new ArgumentOutOfRangeException(nameof(operation), operation, "未知的组件图层操作。");
        }
        MarkChanged();
    }

    /// <summary>在指定坐标处按从上到下的顺序循环选择重叠组件。</summary>
    public void CycleComponentSelectionAt(ReportBand band, double left, double top)
    {
        ArgumentNullException.ThrowIfNull(band);
        List<ReportComponent> hits = band.Components.Where(component => left >= component.Left && left <= component.Left + component.Width
            && top >= component.Top && top <= component.Top + component.Height).Reverse().ToList();
        if (hits.Count == 0) return;
        int currentIndex = SelectedComponent is null ? -1 : hits.IndexOf(SelectedComponent);
        ReportComponent next = hits[(currentIndex + 1) % hits.Count];
        SelectedBand = band;
        SelectedComponent = next;
        ResetComponentSelection(next);
        NotifyChanged();
    }

    private static void RebuildLayerOrder(IList<ReportComponent> target, IEnumerable<ReportComponent> ordered)
    {
        // 先物化顺序再清空原集合，避免延迟枚举读取到已被清空的数据。
        ReportComponent[] snapshot = ordered.ToArray();
        target.Clear();
        foreach (ReportComponent component in snapshot) target.Add(component);
    }
}

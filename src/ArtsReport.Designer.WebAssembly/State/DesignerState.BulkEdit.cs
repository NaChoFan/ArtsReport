using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>提供设计器多选组件的批量尺寸和通用属性编辑能力。</summary>
public sealed partial class DesignerState
{
    /// <summary>以主选组件为基准统一多选组件的宽、高或完整尺寸。</summary>
    public void MatchSelectedComponentSize(ComponentSizeMatch match)
    {
        if (SelectedComponent is null || _selectedComponents.Count < 2) return;
        CaptureEditSnapshot();
        ReportComponent anchor = SelectedComponent;
        foreach (ReportComponent component in _selectedComponents.Where(component => component != anchor))
        {
            double width = match is ComponentSizeMatch.Width or ComponentSizeMatch.Both ? anchor.Width : component.Width;
            double height = match is ComponentSizeMatch.Height or ComponentSizeMatch.Both ? anchor.Height : component.Height;
            ApplyComponentBounds(component, component.Left, component.Top, width, height);
        }
        MarkChanged();
    }

    /// <summary>批量更新选中组件的通用属性；空参数表示保留该属性原值。</summary>
    public void UpdateSelectedCommonProperties(bool? canGrow = null, bool? canShrink = null, bool? canBreak = null, bool? growToBottom = null, ReportComponentShiftMode? shiftMode = null, ReportDockStyle? dock = null, string? styleName = null, bool updateStyleName = false)
    {
        if (_selectedComponents.Count == 0) return;
        CaptureEditSnapshot();
        foreach (ReportComponent component in _selectedComponents)
        {
            if (canGrow.HasValue) component.CanGrow = canGrow.Value;
            if (canShrink.HasValue) component.CanShrink = canShrink.Value;
            if (canBreak.HasValue) component.CanBreak = canBreak.Value;
            if (growToBottom.HasValue) component.GrowToBottom = growToBottom.Value;
            if (shiftMode.HasValue) component.ShiftMode = shiftMode.Value;
            if (dock.HasValue) component.Dock = dock.Value;
            if (updateStyleName) component.StyleName = string.IsNullOrWhiteSpace(styleName) ? null : styleName;
        }
        MarkChanged();
    }

    /// <summary>为全部选中组件添加或移除一个 Anchor 边缘，并为整批修改创建单个撤销节点。</summary>
    /// <param name="anchor">需要切换的锚定边缘。</param>
    /// <param name="enabled">为真时添加边缘，否则移除边缘。</param>
    public void UpdateSelectedAnchor(ReportAnchorStyles anchor, bool enabled)
    {
        if (_selectedComponents.Count == 0 || anchor == ReportAnchorStyles.None) return;
        CaptureEditSnapshot();
        foreach (ReportComponent component in _selectedComponents)
        {
            component.Anchor = enabled ? component.Anchor | anchor : component.Anchor & ~anchor;
        }
        MarkChanged();
    }
}

/// <summary>定义多选组件匹配主选组件尺寸的方式。</summary>
public enum ComponentSizeMatch
{
    /// <summary>仅匹配宽度。</summary>
    Width,
    /// <summary>仅匹配高度。</summary>
    Height,
    /// <summary>同时匹配宽度和高度。</summary>
    Both,
}

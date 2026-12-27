namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>定义设计器内置工作区布局预设。</summary>
public enum DesignerWorkspacePreset
{
    /// <summary>用户手工调整后的自定义布局。</summary>
    Custom,
    /// <summary>工具箱和属性面板均展开的标准布局。</summary>
    Default,
    /// <summary>折叠两侧面板、最大化设计画布的布局。</summary>
    CanvasFocused,
    /// <summary>折叠工具箱并扩大属性面板的属性编辑布局。</summary>
    InspectorFocused,
}

/// <summary>
/// 保存设计器工作区的用户布局偏好，可序列化到浏览器本地存储。
/// </summary>
public sealed class DesignerWorkspaceLayout
{
    /// <summary>获取或设置工具箱是否折叠。</summary>
    public bool PaletteCollapsed { get; set; }

    /// <summary>获取或设置属性面板是否折叠。</summary>
    public bool InspectorCollapsed { get; set; }

    /// <summary>获取或设置工具箱宽度（像素）。</summary>
    public double PaletteWidth { get; set; } = 250;

    /// <summary>获取或设置属性面板宽度（像素）。</summary>
    public double InspectorWidth { get; set; } = 320;
    /// <summary>获取或设置当前工作区预设。</summary>
    public DesignerWorkspacePreset Preset { get; set; } = DesignerWorkspacePreset.Default;

    /// <summary>获取或设置是否交换工具箱与属性面板的左右停靠位置。</summary>
    public bool PanelsSwapped { get; set; }

    /// <summary>获取已展开的数据源名称集合。</summary>
    public HashSet<string> ExpandedDataSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 将外部存储读取的尺寸限制到设计器允许范围，防止旧配置挤压画布。
    /// </summary>
    public void Normalize()
    {
        PaletteWidth = Math.Clamp(double.IsFinite(PaletteWidth) ? PaletteWidth : 250, 190, 440);
        InspectorWidth = Math.Clamp(double.IsFinite(InspectorWidth) ? InspectorWidth : 320, 240, 520);
        if (!Enum.IsDefined(Preset)) Preset = DesignerWorkspacePreset.Custom;
        ExpandedDataSources ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ExpandedDataSources = new HashSet<string>(ExpandedDataSources.Where(name => !string.IsNullOrWhiteSpace(name)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>应用内置布局预设，同时保留面板交换方向和数据源展开状态。</summary>
    /// <param name="preset">目标布局预设。</param>
    public void ApplyPreset(DesignerWorkspacePreset preset)
    {
        Preset = preset;
        switch (preset)
        {
            case DesignerWorkspacePreset.CanvasFocused:
                PaletteCollapsed = true;
                InspectorCollapsed = true;
                break;
            case DesignerWorkspacePreset.InspectorFocused:
                PaletteCollapsed = true;
                InspectorCollapsed = false;
                InspectorWidth = 420;
                break;
            default:
                PaletteCollapsed = false;
                InspectorCollapsed = false;
                PaletteWidth = 250;
                InspectorWidth = 320;
                Preset = DesignerWorkspacePreset.Default;
                break;
        }
        Normalize();
    }
    /// <summary>切换指定数据源的展开状态。</summary>
    /// <param name="dataSourceName">数据源名称。</param>
    /// <returns>切换后是否处于展开状态。</returns>
    public bool ToggleDataSource(string dataSourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataSourceName);
        return ExpandedDataSources.Remove(dataSourceName) ? false : ExpandedDataSources.Add(dataSourceName);
    }
}

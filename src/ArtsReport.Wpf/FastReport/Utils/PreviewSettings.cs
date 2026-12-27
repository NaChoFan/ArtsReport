namespace FastReport.Utils;

/// <summary>兼容宿主对原生预览窗口的任务栏设置。</summary>
public sealed class PreviewSettings
{
    /// <summary>是否为新打开的报表预览显示独立任务栏按钮，默认为显示。</summary>
    public bool ShowInTaskbar { get; set; } = true;
}

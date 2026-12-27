namespace ArtsReport.Layout.Output;

/// <summary>决定一次输出采用组件的哪组可见性设置，分页和表达式结果保持不变。</summary>
public enum RenderPurpose
{
    /// <summary>生成可下载文件，只包含可见且允许导出的组件。</summary>
    Export,

    /// <summary>在屏幕展示所有可见组件，包括仅供预览的操作提示。</summary>
    Preview,

    /// <summary>生成送往打印机的页面，只包含可见且允许打印的组件。</summary>
    Print,
}

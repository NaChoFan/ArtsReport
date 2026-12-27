namespace ArtsReport.Layout;

/// <summary>普通表逻辑列的有效分页快照；与运行列宽分离，Matrix或旧布局可不提供该集合。</summary>
public sealed record TableLayoutColumn
{
    /// <summary>获取初始化时指定的列前换页声明；片段首列忽略，不改变列宽。</summary>
    public bool PageBreak { get; init; }

    /// <summary>获取初始化时指定的有效保留列数，包含本列；组内嵌套声明已在物化时消除。</summary>
    public int KeepColumns { get; init; }
}

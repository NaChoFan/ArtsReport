namespace FastReport;

/// <summary>记录下次准备时是否使用注册数据集重建字典。</summary>
public sealed class ReportDictionary
{
    /// <summary>仅影响当前报表的设计或准备快照。</summary>
    internal bool Refresh { get; private set; }
    /// <summary>丢弃模板中的旧数据源映射，保留页面和参数。</summary>
    public void Clear() => Refresh = true;
}

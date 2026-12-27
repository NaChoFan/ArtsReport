namespace ArtsReport.Core;

/// <summary>表示两个数据源之间的主从字段关系。</summary>
public sealed class ReportDataRelation
{
    /// <summary>获取或设置关系名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置宿主关系的稳定注册引用名；与可显示/改名的Name分离，旧模板为空时兼容按Name匹配。</summary>
    public string ReferenceName { get; set; } = string.Empty;

    /// <summary>获取或设置主数据源名称。</summary>
    public string ParentDataSourceName { get; set; } = string.Empty;

    /// <summary>获取或设置从数据源名称。</summary>
    public string ChildDataSourceName { get; set; } = string.Empty;

    /// <summary>获取或设置主数据源关联列，支持逗号分隔的复合键。</summary>
    public string ParentColumns { get; set; } = string.Empty;

    /// <summary>获取或设置从数据源关联列，支持逗号分隔的复合键。</summary>
    public string ChildColumns { get; set; } = string.Empty;

    /// <summary>获取或设置关系是否启用。</summary>
    public bool Enabled { get; set; } = true;
}

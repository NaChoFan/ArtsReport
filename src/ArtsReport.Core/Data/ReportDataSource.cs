namespace ArtsReport.Core;

/// <summary>
/// 表示报表数据源定义。
/// </summary>
public sealed class ReportDataSource
{
    /// <summary>判定输入是否以 JSON 数组或对象起始。正文交给 JSON 解析器校验，不作为路径探测。</summary>
    public static bool StartsWithJsonContainer(string? value) => value.AsSpan().TrimStart() is ['[' or '{', ..];

    /// <summary>
    /// 获取数据源公开给设计器的字段架构。
    /// </summary>
    public List<ReportDataField> Fields { get; set; } = [];
    /// <summary>
    /// 获取或设置数据源名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置设计器显示别名；内部引用始终使用 <see cref="Name"/>。</summary>
    public string? Alias { get; set; }

    /// <summary>获取或设置数据源是否在 FastReport Dictionary 中启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>获取或设置宿主注册业务对象或表时使用的引用名称。</summary>
    public string? ReferenceName { get; set; }

    /// <summary>
    /// 获取或设置数据源类型。
    /// </summary>
    public ReportDataSourceKind Kind { get; set; } = ReportDataSourceKind.Object;

    /// <summary>
    /// 获取或设置连接字符串、文件路径、接口地址或对象键。
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>获取或设置本数据源引用的数据连接名称。</summary>
    public string? ConnectionName { get; set; }

    /// <summary>获取或设置数据库中的原始表或视图名称。</summary>
    public string? TableName { get; set; }
    /// <summary>获取或设置查询参数集合。</summary>
    public List<ReportDataParameter> Parameters { get; set; } = [];

    /// <summary>获取或设置当前数据源是否调用存储过程。</summary>
    public bool IsStoredProcedure { get; set; }
    /// <summary>
    /// 获取或设置查询语句、JSON 路径或数据选择表达式。
    /// </summary>
    public string? Query { get; set; }
}


/// <summary>
/// 表示数据源中可供设计器绑定的字段定义。
/// </summary>
public sealed class ReportDataField
{
    /// <summary>获取或设置字段名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置设计器显示别名；内部引用始终使用 <see cref="Name"/>。</summary>
    public string? Alias { get; set; }

    /// <summary>获取或设置数据源是否在 FastReport Dictionary 中启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>获取或设置宿主注册业务对象或表时使用的引用名称。</summary>
    public string? ReferenceName { get; set; }

    /// <summary>获取或设置字段显示名称。</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>获取或设置字段数据类型名称。</summary>
    public string DataType { get; set; } = "String";

    /// <summary>获取或设置字段在嵌套对象中的完整路径，例如 Customer.Address.City。</summary>
    public string? Path { get; set; }

    /// <summary>
    /// 获取或设置计算字段表达式。为空时字段值直接来自原始数据；非空时在布局前按当前数据行计算。
    /// </summary>
    public string? Expression { get; set; }
}

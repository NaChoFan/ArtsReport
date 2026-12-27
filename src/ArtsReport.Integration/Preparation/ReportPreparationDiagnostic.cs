namespace ArtsReport.Integration;

/// <summary>本次准备已观察到的组件失败位置快照；仅含模板元数据，不保存业务行、表达式正文或异常对象。</summary>
/// <remarks>索引路径对应失败时根模板，修改/替换模型后不能把旧快照直接当导航授权。不是所有数据、生命周期或嵌套模板错误的完整诊断。</remarks>
public sealed record ReportPreparationDiagnostic
{
    /// <summary>固定错误分类，不由原异常正文生成。</summary>
    public string Code { get; init; } = "COMPONENT_PREPARATION_FAILED";
    /// <summary>固定中文提示；实际异常仍由原Prepare调用抛出。</summary>
    public string Message { get; init; } = "准备时组件处理失败，请检查该组件及其表达式。";
    /// <summary>失败时的组件内部名，不是正文或业务字段值。</summary>
    public string ComponentName { get; init; } = string.Empty;
    /// <summary>组件的CLR类型短名，不包含对象内容。</summary>
    public string ComponentType { get; init; } = string.Empty;
    /// <summary>根模板零基结构路径，例如/Pages/0/Bands/0/Components/0；不含文件系统路径。</summary>
    public string Path { get; init; } = string.Empty;
    /// <summary>仅在布局观察器确认时提供模板属性/定位标记；普通表格格路径为零基，Matrix/Chart保留布局的一基物理位置约定（可含系列/共享源格标记），不是统一JSON指针或业务行号。无法确认则为空。</summary>
    public string? Property { get; init; }
    /// <summary>已观察正文表达式片段的零基序号；非正文片段时为空。</summary>
    public int? FragmentOrdinal { get; init; }
    /// <summary>片段在模板正文中的零基UTF-16起点；不是运行显示文字或业务行位置。</summary>
    public int? Character { get; init; }
}

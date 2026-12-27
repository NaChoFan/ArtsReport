namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 指定从数据字典批量生成组件时使用的常用布局模板。
/// </summary>
public enum DesignerDataFieldLayoutKind
{
    /// <summary>只创建字段值文本，并在高度不足时自动换列。</summary>
    FieldList,

    /// <summary>为每个字段创建“显示名 + 绑定值”的左右配对布局。</summary>
    LabelValue,

    /// <summary>按字段选择顺序创建一张带表头和逐列取值表达式的原生表格。</summary>
    Table,
}

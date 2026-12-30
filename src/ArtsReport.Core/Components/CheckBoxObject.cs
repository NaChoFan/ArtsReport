namespace ArtsReport.Core;

/// <summary>表示可绑定布尔表达式并显示说明文字的复选框组件。</summary>
public sealed class CheckBoxObject : ReportComponent
{
    /// <summary>获取或设置未绑定表达式时的选中状态。</summary>
    public bool IsChecked { get; set; } = true;
    /// <summary>获取或设置返回布尔值的绑定表达式。</summary>
    public string? Expression { get; set; }
    /// <summary>获取或设置复选框右侧说明文字。</summary>
    public string Text { get; set; } = "选项";
    /// <summary>获取或设置勾选颜色。</summary>
    public string CheckColor { get; set; } = "#000000";

    /// <summary>获取或设置选中状态使用的符号。</summary>
    public CheckBoxCheckedSymbol CheckedSymbol { get; set; } = CheckBoxCheckedSymbol.Check;

    /// <summary>获取或设置未选中状态使用的符号。</summary>
    public CheckBoxUncheckedSymbol UncheckedSymbol { get; set; } = CheckBoxUncheckedSymbol.None;

    /// <summary>获取或设置符号笔画相对默认宽度的倍率，兼容范围为 0.2 至 2。</summary>
    public double CheckWidthRatio { get; set; } = 1;

    /// <summary>获取或设置表达式求值为未选中时是否隐藏整个组件。</summary>
    public bool HideIfUnchecked { get; set; }

    /// <summary>获取或设置查看器是否允许用户切换选中状态；设计器仅保存该运行时元数据。</summary>
    public bool Editable { get; set; }

    /// <summary>获取或设置由当前行的加减号控制的直接明细带名称。留空时使用普通布尔复选框。</summary>
    public string? DetailBandName { get; set; }

    /// <summary>获取或设置区分主记录的字段路径。用户临时展开的键由运行参数提供，不写入模板。</summary>
    public string? DetailKeyField { get; set; }
}

/// <summary>指定复选框处于选中状态时绘制的商业版兼容符号。</summary>
public enum CheckBoxCheckedSymbol
{
    /// <summary>绘制勾号。</summary>
    Check,
    /// <summary>绘制交叉线。</summary>
    Cross,
    /// <summary>绘制加号。</summary>
    Plus,
    /// <summary>填充符号区域。</summary>
    Fill,
}

/// <summary>指定复选框处于未选中状态时绘制的商业版兼容符号。</summary>
public enum CheckBoxUncheckedSymbol
{
    /// <summary>不绘制状态符号。</summary>
    None,
    /// <summary>绘制交叉线。</summary>
    Cross,
    /// <summary>绘制减号。</summary>
    Minus,
    /// <summary>绘制从左下到右上的斜线。</summary>
    Slash,
    /// <summary>绘制从左上到右下的反斜线。</summary>
    BackSlash,
}

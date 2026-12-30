namespace ArtsReport.Core;

/// <summary>声明式报表对话框或其中的一个控件。控件只传递值，不在准备报表时创建桌面窗口。</summary>
public sealed class ReportDialogElement
{
    /// <summary>原生对话框或控件类型，只有导入器明确支持的种类参与交互。</summary>
    public string Kind { get; set; } = "DialogPage";

    /// <summary>控件在模板中的唯一名称，表达式通过该名称访问 Text 或 Value。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>控件外观、输入默认值及数据筛选配置。保留原始顺序，空值和缺失属性含义不同。</summary>
    public List<ReportDialogProperty> Properties { get; set; } = [];

    /// <summary>对话框直接包含的控件。普通输入框和按钮不应再包含控件。</summary>
    public List<ReportDialogElement> Controls { get; set; } = [];

    /// <summary>按原生属性名读取声明值，属性未设置时返回空引用。</summary>
    /// <param name="name">区分大小写的属性名，例如 Text、Value、DataColumn。</param>
    /// <returns>原始值，不包含本次预览输入。</returns>
    public string? Get(string name) => Properties.FirstOrDefault(item => item.Name == name)?.Value;

    /// <summary>获取输入值所在的成员名称，按钮和说明文字没有可供绑定的输入值。</summary>
    /// <returns>原生控件成员名称，或空引用。</returns>
    public string? InputMember() => Kind switch
    {
        "TextBoxControl" or "ComboBoxControl" => "Text",
        "DateTimePickerControl" => "Value",
        "CheckBoxControl" => "Checked",
        "CheckedListBoxControl" => "CheckedItems",
        _ => null,
    };

    /// <summary>获取输入控件对应的表达式路径，按钮、说明文字和未支持的控件返回空引用。</summary>
    /// <returns>支持由宿主按完整路径提供运行时值的控件成员名。</returns>
    public string? InputPath() => InputMember() is { } member ? Name + "." + member : null;

    /// <summary>由之前页面或本页的勾选值控制当前页面可见性或控件可用性，缺失的勾选项不触发联动。</summary>
    /// <param name="isChecked">按完整的复选框成员路径读取当前值，不求值任意表达式。</param>
    /// <returns>参数页应显示或输入框应启用时为真。</returns>
    public bool IsActive(Func<string, bool> isChecked)
    {
        bool page = Kind == "DialogPage";
        return Get(page ? "ArtsReport.VisibleWhen" : "ArtsReport.EnableWhen") is { Length: > 0 } path
            ? isChecked(path) : !string.Equals(Get(page ? "Visible" : "Enabled"), "false", StringComparison.OrdinalIgnoreCase);
    }
}

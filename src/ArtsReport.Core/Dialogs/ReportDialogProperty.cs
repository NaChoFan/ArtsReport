namespace ArtsReport.Core;

/// <summary>报表对话框的单项声明。不解析外部资源或运行事件代码。</summary>
public sealed class ReportDialogProperty
{
    /// <summary>原生属性名称，不包含 XML 命名空间和对象名称 Name。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>原始属性文本，保留多行内容、日期格式与空字符串。</summary>
    public string Value { get; set; } = string.Empty;
}

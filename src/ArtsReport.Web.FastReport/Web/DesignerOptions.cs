namespace FastReport.Web;

/// <summary>由业务封装指定设计器所在的公开站点及模板提交委托。</summary>
public sealed class DesignerOptions
{
    /// <summary>旧设计器页面地址，仅使用其公开站点，实际页面由 ArtsReport 提供。</summary>
    public string? Path { get; set; }
    /// <summary>当前设计器为中文界面。</summary>
    public string Locale { get; set; } = "cn";
    /// <summary>接收会话编号、模板文件名和 FRX 文本。返回 OK 才确认保存。</summary>
    public Func<string, string, string, string>? SaveMethod { get; set; }
}

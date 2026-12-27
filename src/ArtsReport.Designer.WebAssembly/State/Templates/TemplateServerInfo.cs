namespace ArtsReport.Designer.WebAssembly.State.Templates;

/// <summary>当前同源站点的模板管理能力及本次启动的显式打开请求。</summary>
internal sealed class TemplateServerInfo
{
    /// <summary>服务是否要求输入管理令牌。</summary>
    public bool RequiresToken { get; set; }

    /// <summary>请求启动时直接进入模板库或指定模板。</summary>
    public bool Open { get; set; }

    /// <summary>请求打开的业务编码，空串表示进入列表。</summary>
    public string Code { get; set; } = "";
}

namespace ArtsReport.Web.Protocol;

/// <summary>经标准输入传递单次快照，不接收业务文件路径或网络地址。</summary>
internal sealed class EngineInput
{
    /// <summary>操作为 prepare、design 或 save。</summary>
    public string Operation { get; set; } = "prepare";
    /// <summary>设计保存为模型 JSON，其余为原始 FRX。</summary>
    public string Template { get; set; } = "";
    /// <summary>本次数据集的注册域。</summary>
    public string Name { get; set; } = "Data";
    /// <summary>刷新设计字典时用业务表重新生成字段。</summary>
    public bool RefreshSchema { get; set; }
    /// <summary>以原始表名登记的列和行。</summary>
    public Dictionary<string, TableInput> Tables { get; set; } = new();
    /// <summary>当前请求的参数，不写回模板。</summary>
    public Dictionary<string, object?> Parameters { get; set; } = new();
    /// <summary>按字体名称登记的宿主替代规则。</summary>
    public Dictionary<string, string> Fonts { get; set; } = new();
}

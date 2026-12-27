using System.Text.Json.Serialization;

namespace ArtsReport.Export.Common;

/// <summary>由受信任的 .NET 宿主显式设置的 ZPL 文件选项。导出器不连接打印机。</summary>
public sealed class ZplExportOptions
{
    /// <summary>允许将已校验的 EPC 和用户区写入命令放入本次 ZPL 文件。默认关闭，不能从模板或 JSON 请求开启。</summary>
    [JsonIgnore]
    public bool EnableRfidEncoding { get; init; }
}

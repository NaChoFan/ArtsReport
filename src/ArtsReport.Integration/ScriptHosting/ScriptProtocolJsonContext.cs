using System.Text.Json.Serialization;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>双方编译相同的协议元数据，原生端无需动态发现任何 CLR 类型。</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ScriptRequest))]
[JsonSerializable(typeof(ScriptReply))]
internal sealed partial class ScriptProtocolJsonContext : JsonSerializerContext
{
    /// <summary>协议升级时主程序与子程序须一起更新。</summary>
    internal const int Version = 1;
}

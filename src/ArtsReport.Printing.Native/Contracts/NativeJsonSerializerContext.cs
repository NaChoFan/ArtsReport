using System.Text.Json.Serialization;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Native;

/// <summary>
/// 提供 Native AOT 兼容的 JSON 序列化元数据。
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PrinterInfo[]))]
[JsonSerializable(typeof(PrintOptions))]
[JsonSerializable(typeof(NativeRenderOptions))]
internal sealed partial class NativeJsonSerializerContext : JsonSerializerContext
{
}

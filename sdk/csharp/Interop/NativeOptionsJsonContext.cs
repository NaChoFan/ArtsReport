using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArtsReport.NativeSdk.Interop;

/// <summary>为 C ABI 选项生成序列化元数据，使禁用 JSON 反射的宿主也能传入选项。</summary>
[JsonSerializable(typeof(NativePrintOptions))]
[JsonSerializable(typeof(NativeRenderOptions))]
internal sealed partial class NativeOptionsJsonContext : JsonSerializerContext
{
    /// <summary>编码打印选项，保留显式传入的零份数与单面设置，由原生后端校验。</summary>
    /// <param name="options">可选的打印设置，未指定的属性由原生后端提供默认值。</param>
    /// <returns>传给原生库的 JSON；未提供选项时返回空引用，供互操作层传递空指针。</returns>
    internal static string? Serialize(NativePrintOptions? options) =>
        options is null ? null : JsonSerializer.Serialize(options, Default.NativePrintOptions);

    /// <summary>为 HTML 预览与 PDF 导出编码同一份渲染选项，保留参数字典中的空值。</summary>
    /// <param name="options">可选的模板格式、数据源与运行时参数。</param>
    /// <returns>传给原生库的 JSON；未提供选项时返回空引用，供互操作层传递空指针。</returns>
    internal static string? Serialize(NativeRenderOptions? options) =>
        options is null ? null : JsonSerializer.Serialize(options, Default.NativeRenderOptions);
}

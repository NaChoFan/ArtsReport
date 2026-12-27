namespace Demo.Web.Models;

/// <summary>
/// 表示返回给浏览器的单个示例卡片元数据，完整涵盖方法用途、核心签名、参数表、预期效果与真实编译源码。
/// </summary>
public sealed class ExampleMetadataDto
{
    /// <summary>
    /// 获取示例唯一标识。
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// 获取示例分类键名。
    /// </summary>
    public required string Category { get; init; }

    /// <summary>
    /// 获取示例分类的中文名称。
    /// </summary>
    public required string CategoryDisplayName { get; init; }

    /// <summary>
    /// 获取示例中文标题。
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 获取核心产品 API 签名。
    /// </summary>
    public required string ApiSignature { get; init; }

    /// <summary>
    /// 获取“这个方法是干啥的”说明。
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// 获取“调用后会有什么效果”的预期说明。
    /// </summary>
    public required string ExpectedEffect { get; init; }

    /// <summary>
    /// 获取交互运行模式（<c>standard</c> 标准接口执行、<c>designer</c> 打开 WASM 设计器、<c>print</c> 需二次确认的服务端打印）。
    /// </summary>
    public required string InteractionMode { get; init; }

    /// <summary>
    /// 获取默认输出文件名（可选）。
    /// </summary>
    public string? DefaultFileName { get; init; }

    /// <summary>
    /// 获取面向开发人员显示的相对源码路径。
    /// </summary>
    public required string SourceFileDisplayName { get; init; }

    /// <summary>
    /// 获取与当前运行程序集完全一致的 C# 源码正文。
    /// </summary>
    public required string SourceCode { get; init; }

    /// <summary>
    /// 获取该示例的参数说明与在线表单规格列表。
    /// </summary>
    public IReadOnlyList<ExampleParameterDto> Parameters { get; init; } = [];
}

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ArtsReport.Desktop.Shared.Designer;

/// <summary>集中校验桌面宿主收到的设计消息，仅允许指定的本地站点与当前会话交互。</summary>
internal static class DesignerBridgeProtocol
{
    /// <summary>单条消息允许的最大字符数，解析前即限制内存占用。</summary>
    internal const int MaximumMessageCharacters = 16 * 1024 * 1024;

    /// <summary>将宿主字符串编码为脚本调用中的 JSON 参数，避免 Native AOT 运行时查找反射元数据。</summary>
    /// <param name="value">模板、预览样本或回执中的文本。空引用与空字符串分别传递。</param>
    /// <returns>包含双引号和必要转义的 JSON 字符串，或不带引号的 null。</returns>
    internal static string EncodeString(string? value) =>
        value is null ? "null" : $"\"{JsonEncodedText.Encode(value)}\"";

    /// <summary>核对来源与当前窗口的协议、主机和端口，排除带用户信息的地址。</summary>
    internal static bool IsTrustedSource(string source, string trustedOrigin = "https://artsreport.example")
    {
        if (!Uri.TryCreate(trustedOrigin, UriKind.Absolute, out var trusted) ||
            !string.IsNullOrEmpty(trusted.UserInfo) || trusted.AbsolutePath != "/" || trusted.Query.Length != 0 || trusted.Fragment.Length != 0)
            return false;
        bool allowed = trusted.Scheme == Uri.UriSchemeHttps && trusted.Host == "artsreport.example" && trusted.IsDefaultPort ||
            trusted.Scheme == Uri.UriSchemeHttp && trusted.IsLoopback;
        return allowed && Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
            uri.Scheme == trusted.Scheme && uri.Host == trusted.Host && uri.Port == trusted.Port && string.IsNullOrEmpty(uri.UserInfo);
    }

    /// <summary>先校验来源和长度，再一次性解析供保存与回执分发共用的消息。</summary>
    /// <returns>由调用方释放的消息文档。非可信站点返回空值。</returns>
    internal static JsonDocument? ParseMessage(string source, string json, string trustedOrigin)
    {
        if (!IsTrustedSource(source, trustedOrigin)) return null;
        if (json.Length > MaximumMessageCharacters) throw new InvalidOperationException("设计器消息超过16Mi字符限制。");
        return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
    }

    /// <summary>提取消息标识，供宿主匹配尚未完成的调用。</summary>
    internal static string? GetRequestId(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var id) &&
        id.ValueKind == JsonValueKind.String ? id.GetString() : null;

    /// <summary>读取指定请求的结果，忽略非可信来源和已失效的回执。</summary>
    internal static JsonElement? ReadResult(string source, string json, string requestId, string trustedOrigin = "https://artsreport.example")
    {
        using var message = ParseMessage(source, json, trustedOrigin);
        if (message is null || GetRequestId(message.RootElement) is not { } id || id != requestId) return null;
        return ReadMatchedResult(message.RootElement);
    }

    /// <summary>校验已匹配请求的回执，并复制结果以便在消息文档释放后使用。</summary>
    internal static JsonElement ReadMatchedResult(JsonElement root)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!names.Add(property.Name)) throw new InvalidOperationException("设计器消息包含重复字段。");
        if (root.TryGetProperty("error", out var error))
            throw new InvalidOperationException(error.ValueKind == JsonValueKind.String ? error.GetString() : "设计器回传错误格式不正确。");
        if (!root.TryGetProperty("value", out var value)) throw new InvalidOperationException("设计器消息缺少结果。");
        return value.Clone();
    }

    /// <summary>校验独立收到的保存消息，并读取当前会话的保存请求。</summary>
    internal static DesignerSaveRequest? ReadSave(string source, string json, string session, string trustedOrigin = "https://artsreport.example")
    {
        using var message = ParseMessage(source, json, trustedOrigin);
        return message is null ? null : ReadSave(message.RootElement, session);
    }

    /// <summary>从已通过来源和长度校验的文档读取保存请求，忽略其他消息和过期会话。</summary>
    internal static DesignerSaveRequest? ReadSave(JsonElement root, string session)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String || type.GetString() != "artsreport-save") return null;
        if (!root.TryGetProperty("session", out var key) || key.ValueKind != JsonValueKind.String || key.GetString() != session) return null;
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!names.Add(property.Name) || property.Name is not ("type" or "session" or "id" or "copy" or "content"))
                throw new InvalidOperationException("保存消息包含重复或未知字段。");
        if (!root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
            !Guid.TryParseExact(id.GetString(), "N", out _) || !root.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.String || !root.TryGetProperty("copy", out var copy) ||
            copy.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidOperationException("保存消息字段不完整或格式不正确。");
        return new(id.GetString()!, content.GetString()!, copy.GetBoolean());
    }

    internal static DesignerDatabaseRequest? ReadDatabase(string source, string json, string session, string trustedOrigin = "https://artsreport.example")
    {
        using JsonDocument? message = ParseMessage(source, json, trustedOrigin);
        return message is null ? null : ReadDatabase(message.RootElement, session);
    }

    internal static DesignerDatabaseRequest? ReadDatabase(JsonElement root, string session)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) ||
            type.ValueKind != JsonValueKind.String || type.GetString() != "artsreport-db") return null;
        if (!root.TryGetProperty("session", out var key) || key.ValueKind != JsonValueKind.String || key.GetString() != session) return null;
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!names.Add(property.Name) || property.Name is not ("type" or "session" or "id" or "action" or "payload"))
                throw new InvalidOperationException("数据库代理消息包含重复或未知字段。");
        if (!root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
            !Guid.TryParseExact(id.GetString(), "N", out _) ||
            !root.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("数据库代理消息字段不完整或格式不正确。");
        string actionName = action.GetString()!;
        if (actionName is not ("providers" or "test" or "tables" or "columns" or "preview"))
            throw new InvalidOperationException("数据库代理消息包含不支持的动作。");
        return new(id.GetString()!, actionName, payload.GetString()!);
    }
}

internal sealed record DesignerDatabaseRequest(string Id, string Action, string PayloadJson);

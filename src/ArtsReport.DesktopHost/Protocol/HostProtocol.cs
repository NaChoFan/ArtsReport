using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ArtsReport.Integration;

namespace ArtsReport.DesktopHost.Protocol;

/// <summary>伴随窗口的有界管道协议；只接收模板与数据，不接受任意进程或文件路径指令。</summary>
internal static class HostProtocol
{
    internal const int MaximumBytes = 16 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly object OutputLock = new();

    internal static string? ReadFrame(Stream input)
    {
        using MemoryStream frame = new();
        int value;
        while ((value = input.ReadByte()) >= 0 && value != '\n')
        {
            if (frame.Length >= MaximumBytes) throw new InvalidDataException("窗口请求超过16MiB限制。");
            frame.WriteByte((byte)value);
        }
        if (value < 0 && frame.Length == 0) return null;
        if (value < 0) throw new InvalidDataException("窗口请求缺少结束换行。");
        return Utf8.GetString(frame.GetBuffer(), 0, checked((int)frame.Length));
    }

    internal static JsonDocument Parse(string content)
    {
        JsonDocument document = JsonDocument.Parse(content, new() { MaxDepth = 32 });
        try { CheckDuplicates(document.RootElement); return document; }
        catch { document.Dispose(); throw; }
    }

    private static void CheckDuplicates(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("窗口请求包含重复字段。");
                CheckDuplicates(property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) CheckDuplicates(item);
    }

    internal static void RequireFields(JsonElement root, params string[] allowed)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("窗口请求必须为JSON对象。");
        foreach (var property in root.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal)) throw new InvalidDataException("窗口请求含未知字段：" + property.Name);
        if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("不支持的窗口协议版本。");
    }

    internal static async Task LoadAsync(Report report, JsonElement root, bool allowBlank, CancellationToken token)
    {
        RequireFields(root, "version", "templateFileName", "template", "data", "parameters", "savePath");
        if (root.TryGetProperty("template", out var template))
        {
            string fileName = root.GetProperty("templateFileName").GetString() ?? "";
            if (fileName.Length == 0 || fileName.IndexOfAny(['/', '\\', ':']) >= 0 || Path.GetFileName(fileName) != fileName ||
                !new[] { ".json", ".xml", ".frx" }.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("模板名必须为JSON、XML或FRX文件名。");
            await report.LoadContentAsync(template.GetString() ?? throw new InvalidDataException("模板正文不能为空。"), fileName, token);
        }
        else if (!allowBlank || root.TryGetProperty("templateFileName", out _)) throw new InvalidDataException("请提供模板正文和格式文件名。");

        // 仅私有原生设计入口接受可信客户端明确授权的保存路径；Web接口不使用此字段。
        if(root.TryGetProperty("savePath",out var savePath))
        {
            string path=savePath.GetString()??"";
            if(!allowBlank||!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\.\",StringComparison.Ordinal)||
               !new[]{".json",".xml",".frx"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("设计保存目标必须为客户端授权的完整模板文件路径。");
            report.FileName=path;
        }

        if (root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind != JsonValueKind.Object) throw new InvalidDataException("data必须为数据源名称到数组/对象的映射。");
            HashSet<string> sourceNames=new(StringComparer.OrdinalIgnoreCase);
            foreach (var source in data.EnumerateObject())
            {
                if(!sourceNames.Add(source.Name))throw new InvalidDataException("数据源名称大小写冲突。");
                if (string.IsNullOrWhiteSpace(source.Name)) throw new InvalidDataException("数据源名不能为空。");
                var rows = source.Value.ValueKind switch
                {
                    JsonValueKind.Array => source.Value.EnumerateArray().ToArray(),
                    JsonValueKind.Object => new[] { source.Value },
                    _ => throw new InvalidDataException("数据源内容必须为数组或对象。")
                };
                // 先物化校验所有行，即使模板没有使用该数据源也不能跳过协议边界。
                var materialized=rows.Select(row=>
                {
                    if(row.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("每行数据必须为对象。");
                    Dictionary<string,object?> values=new(StringComparer.OrdinalIgnoreCase);
                    foreach(var field in row.EnumerateObject())
                        if(!values.TryAdd(field.Name,Scalar(field.Value)))throw new InvalidDataException("数据字段名大小写冲突。");
                    return values;
                }).ToArray();
                report.RegisterData(source.Name,materialized,row=>row);
            }
        }
        if (root.TryGetProperty("parameters", out var parameters))
        {
            if (parameters.ValueKind != JsonValueKind.Object) throw new InvalidDataException("parameters必须为参数名和值的映射。");
            HashSet<string> parameterNames=new(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in parameters.EnumerateObject())
            {
                if(!parameterNames.Add(parameter.Name))throw new InvalidDataException("参数名称大小写冲突。");
                report.SetParameter(parameter.Name, Scalar(parameter.Value));
            }
        }
    }

    private static object? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null, JsonValueKind.String => value.GetString(),
        JsonValueKind.True => true, JsonValueKind.False => false,
        JsonValueKind.Number => value.TryGetInt64(out long number) ? number : value.GetDecimal(),
        _ => throw new InvalidDataException("字段和参数值必须为字符串、数值、布尔值或null。")
    };

    internal static void Write(object frame)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(frame, JsonOptions);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("窗口响应超过16MiB限制。");
        lock (OutputLock)
        {
            var output = Console.OpenStandardOutput();
            output.Write(bytes); output.WriteByte((byte)'\n'); output.Flush();
        }
    }
}

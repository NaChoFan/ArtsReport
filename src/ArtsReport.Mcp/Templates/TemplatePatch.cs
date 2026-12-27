using System.Globalization;
using System.Text.Json.Nodes;

namespace ArtsReport.Mcp;

/// <summary>对独立JSON候选应用有限的JSON Patch操作，不改变来源正文或任何磁盘文件。</summary>
internal static class TemplatePatch
{
    internal static string Apply(string content, JsonArray operations)
    {
        if (operations.Count is < 1 or > 100) throw new ArgumentException("每批编辑必须包含1至100项操作。");
        JsonNode root = JsonNode.Parse(content) ?? throw new ArgumentException("模板不能为空。");
        foreach (JsonNode? node in operations)
        {
            JsonObject operation = node as JsonObject ?? throw new ArgumentException("编辑操作必须为对象。");
            string kind = operation["op"]?.GetValue<string>() ?? throw new ArgumentException("编辑操作缺少op。");
            string path = operation["path"]?.GetValue<string>() ?? throw new ArgumentException("编辑操作缺少path。");
            if (kind is not ("add" or "replace" or "remove" or "test")) throw new ArgumentException("仅支持add、replace、remove、test。");
            if (operation.Any(item => item.Key is not ("op" or "path" or "value"))) throw new ArgumentException("编辑操作包含未知属性。");
            if (kind != "remove" && !operation.ContainsKey("value")) throw new ArgumentException("该编辑操作必须提供value，允许显式null。");
            string[] tokens = ParsePath(path);
            JsonNode parent = root;
            foreach (string token in tokens[..^1]) parent = Find(parent, token) ?? throw new ArgumentException($"编辑路径不存在：{path}。");
            ApplyOne(parent, tokens[^1], kind, operation["value"]);
        }
        return root.ToJsonString();
    }

    private static string[] ParsePath(string path)
    {
        if (!path.StartsWith('/') || path.Length > 2048) throw new ArgumentException("编辑路径须为非空JSON Pointer，且不能替换整个根对象。");
        string[] tokens = path[1..].Split('/');
        foreach (string token in tokens)
            for (int index = 0; index < token.Length; index++)
                if (token[index] == '~' && (++index >= token.Length || token[index] is not ('0' or '1')))
                    throw new ArgumentException("JSON Pointer转义无效。");
        return tokens.Select(token => token.Replace("~1", "/").Replace("~0", "~")).ToArray();
    }

    private static JsonNode? Find(JsonNode parent, string key) => parent switch
    {
        JsonObject item when item.ContainsKey(key) => item[key],
        JsonArray array => array[Index(key, array.Count, false)],
        _ => throw new ArgumentException($"编辑路径不存在：{key}。"),
    };

    private static void ApplyOne(JsonNode parent, string key, string kind, JsonNode? value)
    {
        if (kind == "test")
        {
            if (!JsonNode.DeepEquals(Find(parent, key), value)) throw new ArgumentException("编辑前置值检查失败，模板未变更。");
            return;
        }
        if (parent is JsonObject item)
        {
            // 模型已由产品序列化器规范化；拒绝拼错属性被反序列化器静默忽略。
            if (!item.ContainsKey(key)) throw new ArgumentException($"未知模型属性：{key}。");
            if (kind == "remove") item.Remove(key);
            else item[key] = value?.DeepClone();
            return;
        }
        if (parent is not JsonArray array) throw new ArgumentException("编辑目标父级必须为对象或数组。");
        int index = Index(key, array.Count, kind == "add");
        if (kind == "add") array.Insert(index, value?.DeepClone());
        else if (kind == "remove") array.RemoveAt(index);
        else array[index] = value?.DeepClone();
    }

    private static int Index(string token, int count, bool append)
    {
        if (append && token == "-") return count;
        if (token.Length == 0 || (token.Length > 1 && token[0] == '0') || !token.All(char.IsAsciiDigit)
            || !int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            || index < 0 || index > count || (!append && index == count))
            throw new ArgumentException("数组下标无效或越界。");
        return index;
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArtsReport.Mcp;

// stdout专用于MCP逐行JSON-RPC，启动错误及诊断仅写stderr。
if (args.Length != 2 || args[0] != "--template-directory" || !Path.IsPathFullyQualified(args[1]))
{
    await Console.Error.WriteLineAsync("用法：ArtsReport.Mcp --template-directory <模板目录绝对路径>");
    return 2;
}
string directory = Path.GetFullPath(args[1]);
Directory.CreateDirectory(directory);
TemplateTools tools = new(directory);
Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = new UTF8Encoding(false);
bool initialized = false;
bool ready = false;
McpLineReader input = new(Console.OpenStandardInput());
while (true)
{
    var frame = await input.ReadAsync();
    if (frame.Content is null && frame.Error is null) break;
    if (frame.Error is not null)
    {
        await Console.Out.WriteLineAsync(JsonSerializer.Serialize(Error(null, -32700, frame.Error)));
        continue;
    }
    string line = frame.Content!;
    JsonNode? id = null;
    object response;
    try
    {
        JsonObject request = JsonNode.Parse(line) as JsonObject ?? throw new McpProtocolException(-32600, "请求必须是对象。");
        if (request.ContainsKey("id"))
        {
            if (request["id"] is not JsonValue value || (!value.TryGetValue<string>(out _) && !value.TryGetValue<long>(out _)))
                throw new McpProtocolException(-32600, "请求id必须是字符串或整数。");
            id = request["id"]?.DeepClone();
        }
        if (request["jsonrpc"] is not JsonValue version || !version.TryGetValue<string>(out string? rpcVersion) || rpcVersion != "2.0")
            throw new McpProtocolException(-32600, "需要JSON-RPC 2.0。");
        if (request["method"] is not JsonValue methodValue || !methodValue.TryGetValue<string>(out string? method) || string.IsNullOrEmpty(method))
            throw new McpProtocolException(-32600, "缺少有效method。");
        if (request.ContainsKey("params") && request["params"] is not JsonObject)
            throw new McpProtocolException(-32602, "MCP params必须是对象。");
        if (id is null)
        {
            if (method == "notifications/initialized" && initialized) ready = true;
            continue;
        }
        if (method == "initialize")
        {
            if (initialized) throw new McpProtocolException(-32600, "连接已经初始化。");
            if (request["params"] is not JsonObject init
                || init["protocolVersion"] is not JsonValue protocol || !protocol.TryGetValue<string>(out string? requestedVersion) || string.IsNullOrWhiteSpace(requestedVersion)
                || init["capabilities"] is not JsonObject || init["clientInfo"] is not JsonObject client
                || client["name"] is not JsonValue clientName || !clientName.TryGetValue<string>(out _)
                || client["version"] is not JsonValue clientVersion || !clientVersion.TryGetValue<string>(out _))
                throw new McpProtocolException(-32602, "initialize缺少有效protocolVersion、capabilities或clientInfo。");
            initialized = true;
            response = new { jsonrpc = "2.0", id, result = new
            {
                protocolVersion = "2025-11-25", capabilities = new { tools = new { listChanged = false } },
                serverInfo = new { name = "ArtsReport", version = "0.1.0" },
                instructions = "先describe_model查询模型，再create_template获取JSON，用add_text或edit_template编辑，通过validate_template检查结构，preview_template查看设计预览，convert_template转换格式，save_template保存。更新须先read_template并把返回sha256传给save_template.expectedSha256；冲突时重读合并。坐标为Band内局部毫米，组件$type必须保留。文件可由产品WASM设计器打开。脚本仅保存不执行；设计预览不执行表达式或数据查询，不替代业务数据验证。保存拒绝Error。",
            } };
        }
        else if (method == "ping") response = new { jsonrpc = "2.0", id, result = new { } };
        else if (!ready) response = Error(id, -32600, "请先initialize并发送notifications/initialized。");
        else if (method == "tools/list") response = new { jsonrpc = "2.0", id, result = new { tools = ToolCatalog.All } };
        else if (method == "tools/call")
        {
            JsonObject parameters = request["params"] as JsonObject ?? throw new ArgumentException("缺少工具参数。");
            string name = parameters["name"]?.GetValue<string>() ?? "";
            if (!ToolCatalog.Names.Contains(name)) response = Error(id, -32602, "未知工具。");
            else
            {
                try
                {
                    if (parameters.ContainsKey("arguments") && parameters["arguments"] is not JsonObject)
                        throw new ArgumentException("arguments必须是对象。");
                    JsonObject arguments = parameters["arguments"] as JsonObject ?? new();
                    ToolCatalog.Validate(name, arguments);
                    object result = await tools.CallAsync(name, arguments);
                    response = new { jsonrpc = "2.0", id, result = new { content = new[] { new { type = "text", text = JsonSerializer.Serialize(result) } }, isError = false } };
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    response = new { jsonrpc = "2.0", id, result = new { content = new[] { new { type = "text", text = "TEMPLATE_ERROR：" + error.Message } }, isError = true } };
                }
            }
        }
        else response = Error(id, -32601, "不支持的方法。");
    }
    catch (McpProtocolException error) { response = Error(id, error.Code, error.Message); }
    catch (JsonException error) { response = Error(id, -32700, error.Message); }
    catch (Exception error) when (error is not OutOfMemoryException) { response = Error(id, -32602, error.Message); }
    await Console.Out.WriteLineAsync(JsonSerializer.Serialize(response));
}
return 0;

static object Error(JsonNode? id, int code, string message) => new { jsonrpc = "2.0", id, error = new { code, message } };

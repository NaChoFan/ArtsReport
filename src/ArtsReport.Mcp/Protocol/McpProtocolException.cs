namespace ArtsReport.Mcp;

/// <summary>区分JSON语法错误与结构合法但不符合JSON-RPC/MCP契约的请求。</summary>
internal sealed class McpProtocolException(int code, string message) : Exception(message)
{
    internal int Code { get; } = code;
}

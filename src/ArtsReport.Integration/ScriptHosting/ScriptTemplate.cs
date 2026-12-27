using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>同一会话只在模板变更时传输新内容，避免替换未改变的模型及其中的对象引用。</summary>
internal sealed class ScriptTemplate
{
    private byte[]? _last;

    /// <summary>取得首份或已变化的模型快照。</summary>
    internal byte[]? Capture(ReportDocument document)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(document, ReportJsonSerializerContext.Default.ReportDocument);
        if (bytes.AsSpan().SequenceEqual(_last)) return null;
        return _last = bytes;
    }

    /// <summary>恢复对端已修改的模板，此操作不执行脚本或解析程序集。</summary>
    internal ReportDocument Read(byte[] bytes)
    {
        ReportDocument document = JsonSerializer.Deserialize(bytes, ReportJsonSerializerContext.Default.ReportDocument)
            ?? throw new ReportScriptException("ScriptHost 收到空模板。");
        _last = bytes;
        return document;
    }
}

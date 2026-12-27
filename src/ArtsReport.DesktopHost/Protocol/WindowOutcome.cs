using System.Text.Json.Serialization;
using ProductReport = ArtsReport.Wpf.Report;

namespace ArtsReport.DesktopHost.Protocol;

// 保存事实与窗口最终状态独立：清理失败或回传超限都不能撤销已经提交的保存。
internal sealed class WindowOutcome
{
    [JsonPropertyName("version")] public int Version => 1;
    [JsonPropertyName("state")] public string State { get; set; } = "completed";
    [JsonPropertyName("saved")] public bool Saved { get; set; }
    [JsonPropertyName("templateFileName")] public string? TemplateFileName { get; set; }
    [JsonPropertyName("template")] public string? Template { get; set; }
    [JsonPropertyName("templateUnavailable")] public bool TemplateUnavailable { get; set; }
    [JsonPropertyName("filePath")] public string? FilePath { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }

    internal void Fail(string message)
    {
        State = "failed";
        Error = (Error is null ? message : Error + "；" + message);
        if (Error.Length > 2000) Error = Error[..2000];
    }
    internal static async Task<WindowOutcome> CaptureAsync(bool saved, string state, string? error, Func<Task<string>> serialize)
    {
        WindowOutcome result = new() { Saved = saved, State = state };
        if (error is not null) result.Fail(error);
        if (saved)
        {
            try { result.Template = await serialize(); result.TemplateFileName = "report.artsreport.json"; }
            catch (Exception failure) { result.TemplateUnavailable = true; result.Fail("已保存，但模板回传失败：" + failure.Message); }
        }
        return result;
    }
    internal static async Task<WindowOutcome> CaptureAsync(ProductReport report, string state, string? error)
    {
        var outcome=await CaptureAsync(report.DesignSaveVersion > 0, state, error, () => report.SaveContentAsync("report.artsreport.json"));
        outcome.FilePath=report.FileName;
        return outcome;
    }

    internal int Write(Action<object> write)
    {
        try { write(this); }
        catch (System.IO.InvalidDataException)
        {
            Template = null; TemplateFileName = null; TemplateUnavailable = Saved;
            Fail(Saved ? "设计已保存，但完整模板响应超过16MiB；调用方必须重新加载，不能继续使用旧模板。" : "窗口响应超过16MiB。");
            write(this);
        }
        return State switch { "completed" => 0, "canceled" => 3, _ => 1 };
    }
}

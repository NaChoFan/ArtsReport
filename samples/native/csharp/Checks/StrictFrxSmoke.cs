using System.Text;
using NativeSmokeTest.Interop;

namespace NativeSmokeTest.Checks;

/// <summary>真实C ABI运行时必须拒绝已知有损FRX，不以设计行或实线冒充成功输出。</summary>
internal static class StrictFrxSmoke
{
    /// <summary>检查HTML/PDF拒绝通用虚线和ManualBuild，并在拒绝后恢复正常模板输出。</summary>
    internal static void Verify(NativeReportLibrary native, string root, string outputDirectory)
    {
        string path = Path.Combine(root, "samples", "fastreport", "unsupported-native-cell-uniform-border.frx");
        string unsupported = File.ReadAllText(path, Encoding.UTF8);
        string supported = unsupported.Replace("Border.Style=\"Dash\"", "Border.Style=\"Solid\"", StringComparison.Ordinal)
            .Replace("不能丢弃的虚线", "正常实线恢复", StringComparison.Ordinal);
        string manual = supported.Replace("<TableObject Name=", "<TableObject ManualBuildEvent=\"BuildRows\" Name=", StringComparison.Ordinal);
        const string options = "{\"templateFileName\":\"strict.frx\"}";
        foreach (var item in new[] { (Template: unsupported, Code: "FRX_TABLE_CELL_BORDER_UNSUPPORTED"), (Template: manual, Code: "FRX_TABLE_MANUAL_BUILD_UNSUPPORTED") })
        {
            string prefix = Path.Combine(outputDirectory, $"strict-rejected-{Guid.NewGuid():N}");
            Reject(() => native.RenderPreviewHtml(item.Template, null, prefix + ".html", options), item.Code);
            Reject(() => native.ExportPdf(item.Template, null, prefix + ".pdf", options), item.Code);
            if (File.Exists(prefix + ".html") || File.Exists(prefix + ".pdf"))
                throw new InvalidOperationException("有损FRX被拒绝后不应留下看似成功的输出文件。");
        }
        string recovery = Path.Combine(outputDirectory, "strict-frx-recovery.html");
        native.RenderPreviewHtml(supported, null, recovery, options);
        if (!File.ReadAllText(recovery).Contains("正常实线恢复", StringComparison.Ordinal))
            throw new InvalidOperationException("有损模板拒绝后正常实线模板没有恢复输出。");
        Console.WriteLine("Native strict FRX uniform style/ManualBuild HTML/PDF rejection + recovery: passed.");
    }

    /// <summary>必须得到预期导入能力诊断，其他错误不能算严格策略验证成功。</summary>
    private static void Reject(Action action, string code)
    {
        try { action(); }
        catch (InvalidOperationException error) when (error.Message.Contains(code, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"原生入口未按{code}明确拒绝有损模板。");
    }
}

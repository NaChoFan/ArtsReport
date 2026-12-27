using System.Text;
using NativeSmokeTest.Interop;

namespace NativeSmokeTest.Checks;

/// <summary>真实C ABI的JSON架构和正文边界探针；仅使用仓库样本，不提交打印。</summary>
internal static class JsonSchemaSmoke
{
    /// <summary>验证Decimal精度、日期格式及路径拒绝；每项实际经过所加载的Native动态库。</summary>
    internal static void Verify(NativeReportLibrary native, string root, string outputDirectory)
    {
        const string options = "{\"templateFileName\":\"schema.frx\",\"dataSourceName\":\"Orders\"}";
        string decimalTemplate = File.ReadAllText(Path.Combine(root, "samples", "fastreport", "advanced-native-json-decimal.frx"));
        string decimalPath = Path.Combine(outputDirectory, "json-decimal.html");
        native.RenderPreviewHtml(decimalTemplate, "[{\"Amount\":9007199254740993.25}]", decimalPath, options);
        if (!File.ReadAllText(decimalPath).Contains("9007199254740993.25", StringComparison.Ordinal))
            throw new InvalidOperationException("原生JSON Decimal金额未保留声明精度。");

        string dateTemplate = File.ReadAllText(Path.Combine(root, "samples", "fastreport", "advanced-native-json-date.frx"));
        string datePath = Path.Combine(outputDirectory, "json-date.html");
        native.RenderPreviewHtml(dateTemplate, "[{\"CreatedAt\":\"2026-10-22T13:14:15\",\"Active\":true}]", datePath, options);
        if (!File.ReadAllText(datePath).Contains("2026-10-22 13:14:15", StringComparison.Ordinal))
            throw new InvalidOperationException("原生JSON日期未按字典声明进入日期格式化。");
        Reject(() => native.RenderPreviewHtml(dateTemplate, "[{\"CreatedAt\":\"not-a-date\"}]",
            Path.Combine(outputDirectory, $"invalid-date-{Guid.NewGuid():N}.html"), options));

        string fixturePath = Path.Combine(root, "samples", "templates", "invoice.artsreport.json");
        string fixture = File.ReadAllText(fixturePath, Encoding.UTF8);
        const string invoiceOptions = "{\"templateFileName\":\"invoice.json\",\"dataSourceName\":\"Items\"}";
        Reject(() => native.RenderPreviewHtml(fixture, fixturePath,
            Path.Combine(outputDirectory, $"rejected-path-{Guid.NewGuid():N}.html"), invoiceOptions));
        Reject(() => native.ExportPdf(fixture, fixturePath,
            Path.Combine(outputDirectory, $"rejected-path-{Guid.NewGuid():N}.pdf"), invoiceOptions));
        string nestedTemplate = File.ReadAllText(Path.Combine(root, "samples", "fastreport", "advanced-native-json-nested.frx"));
        string nestedPath = Path.Combine(outputDirectory, "json-nested.html");
        native.RenderPreviewHtml(nestedTemplate, "[{\"Customer\":{\"Name\":\"原生嵌套客户\",\"Amount\":12.5,\"CreatedAt\":\"2026-10-22T13:14:15\"}}]", nestedPath, options);
        string nestedHtml = File.ReadAllText(nestedPath);
        foreach (string expected in new[] { "原生嵌套客户", "12.5", "2026-10-22" })
            if (!nestedHtml.Contains(expected, StringComparison.Ordinal)) throw new InvalidOperationException($"原生嵌套字段未输出{expected}。");
        Reject(() => native.RenderPreviewHtml(decimalTemplate, "[{\"Amount\":1,\"amount\":2}]",
            Path.Combine(outputDirectory, $"duplicate-key-{Guid.NewGuid():N}.html"), options));
        // 失败不能污染同一Native库后续请求的正文绑定和错误状态。
        string recoveryPath = Path.Combine(outputDirectory, "json-recovery.html");
        native.RenderPreviewHtml(decimalTemplate, "[{\"Amount\":12.5}]", recoveryPath, options);
        if (!File.ReadAllText(recoveryPath).Contains("12.5", StringComparison.Ordinal))
            throw new InvalidOperationException("原生请求失败后未能恢复正常JSON渲染。");
        Console.WriteLine("Native JSON Decimal/date/nested schema + duplicate/path rejection + recovery: passed.");
    }

    /// <summary>失败必须来自C ABI错误返回，不能将没有执行或空错误当作拒绝成功。</summary>
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException error) when (!string.IsNullOrWhiteSpace(error.Message)) { return; }
        throw new InvalidOperationException("原生入口没有明确拒绝无效的JSON正文或字段。");
    }
}

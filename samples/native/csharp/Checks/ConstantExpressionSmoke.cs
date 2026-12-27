using System.Net;
using System.Text.Json;
using NativeSmokeTest.Interop;

namespace NativeSmokeTest.Checks;

/// <summary>通过真实C ABI验证常量表达式；只生成文件，不提交任何打印任务。</summary>
internal static class ConstantExpressionSmoke
{
    /// <summary>通过正式C# SDK验证参数序列化和UTF8调用链，而不是只验证示例自带的P/Invoke封装。</summary>
    internal static void VerifyCSharpSdk(string libraryPath, string outputDirectory)
    {
        using var sdk = ArtsReport.NativeSdk.ArtsReportNativeClient.Load(libraryPath);
        string template = CreateTemplate("Parameters.Caption");
        string path = Path.Combine(outputDirectory, "csharp-sdk-parameters.html");
        sdk.RenderPreviewHtml(template, null, path, new()
        {
            TemplateFileName = "sdk.artsreport.json", Parameters = new() { ["Caption"] = "正式SDK参数验收" },
        });
        if (!File.ReadAllText(path).Contains("正式SDK参数验收", StringComparison.Ordinal))
            throw new InvalidOperationException("正式C# SDK参数没有进入实际原生预览。");
        Console.WriteLine("C# SDK -> native runtime parameters: passed.");
    }

    /// <summary>以实际HTML正文验证数值、字符串和常量函数，不能仅凭原生编译成功宣称可用。</summary>
    internal static void Verify(NativeReportLibrary native, string outputDirectory)
    {
        (string Expression, string Expected)[] cases =
        [
            ("1+2*3", "7"), ("(1+2)*3", "9"), ("-2+5", "3"),
            ("2147483648+2", "2147483650"), ("1.5*2", "3.0"), ("1e2+3", "103"),
            ("5/2", "2.5"), ("5%2", "1"), ("'中''文'+'报表'", "中'文报表"),
            ("NULL+1", ""), ("IsNull(NULL,2)+1", "3"), ("IIF(True,2,3)+1", "3"),
            ("Convert('2','System.Int32')+1", "3"), ("Convert('2.5','System.Decimal')+1", "3.5"),
            ("Len('a+b')+1", "4"), ("Substring('a+b',2,2)+'x'", "+bx"), ("Trim(' a+b ')+'x'", "a+bx"),
        ];
        for (int index = 0; index < cases.Length; index++)
        {
            string template = CreateTemplate(cases[index].Expression);
            string path = Path.Combine(outputDirectory, $"constant-{index + 1}.html");
            native.RenderPreviewHtml(template, null, path, "{\"templateFileName\":\"constant.artsreport.json\"}");
            string expected = ">" + WebUtility.HtmlEncode(cases[index].Expected) + "</div>";
            if (!File.ReadAllText(path).Contains(expected, StringComparison.Ordinal))
                throw new InvalidOperationException($"Native常量表达式结果不匹配：{cases[index].Expression}，预期{cases[index].Expected}。");
        }
        Console.WriteLine($"Native constant-expression HTML cases: {cases.Length} passed. No printing invoked.");

        string frx = "<Report><Dictionary><Parameter Name=\"Caption\" DataType=\"System.String\"/></Dictionary><ReportPage Name=\"P\"><ReportTitleBand Name=\"Title\" Height=\"56.7\"><TextObject Name=\"V\" Width=\"567\" Height=\"37.8\" Text=\"[Parameters.Caption]\"/></ReportTitleBand></ReportPage></Report>";
        string frxPath = Path.Combine(outputDirectory, "frx-parameters.html");
        native.RenderPreviewHtml(frx, null, frxPath, "{\"templateFileName\":\"native.frx\",\"parameters\":{\"Caption\":\"业务参数验收\"}}");
        if (!File.ReadAllText(frxPath).Contains("业务参数验收", StringComparison.Ordinal))
            throw new InvalidOperationException("Native FRX格式和运行参数没有进入实际预览。");
        Console.WriteLine("Native camelCase FRX + runtime parameters: passed.");

        bool rejected = false;
        try { native.RenderPreviewHtml("not-json", null, Path.Combine(outputDirectory, "invalid.html"), "{\"templateFileName\":\"invalid.artsreport.json\"}"); }
        catch (InvalidOperationException exception) when (exception.Message.Contains("模板", StringComparison.Ordinal)) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("非法模板没有通过真实fa_last_error返回中文原因。");
        Console.WriteLine("Native invalid-template + fa_last_error: passed.");
    }

    private static string CreateTemplate(string expression) => JsonSerializer.Serialize(new
    {
        schemaVersion = "1.0", name = "Native常量回归",
        pages = new[] { new { name = "P", bands = new[] { new
        {
            name = "Title", kind = "ReportTitle", height = 15,
            components = new object[] { new Dictionary<string, object?>
            {
                ["$type"] = "text", ["name"] = "Value", ["width"] = 150, ["height"] = 10, ["expression"] = expression,
            } },
        } } } },
    });
}

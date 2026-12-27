using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Scripting.DisplayRules;

namespace PackageConsumer.Checks;

/// <summary>通过 NuGet 的公开接口对比普通应用和原生应用对字面量及只读规则的处理。</summary>
internal static class StaticExpressionChecks
{
    /// <summary>检查字符串解码、字符类型和规则识别。任一模式产生不同的业务结果时终止验收。</summary>
    /// <exception cref="InvalidDataException">表达式被错误解码、规则未生效，或无效声明被误识别。</exception>
    internal static void Verify()
    {
        BasicReportExpressionEvaluator evaluator = new();
        ExpressionEvaluationOptions options = new();
        (string Input, object Value)[] cases =
        [
            ("\"[Fields.Name]\"", "[Fields.Name]"),
            ("\"\\x41\\u4E2D\\U0001F60A\"", "A中😊"),
            ("'\\n'", '\n'),
            ("@\"\\n\"\"[Fields.X]\"", "\\n\"[Fields.X]"),
            ("\"\"\"a\\b\"\"\"", "a\\b"),
            ("\"\"\"\r\n  甲\r\n    乙\r\n  \"\"\"", "甲\r\n  乙"),
            ("\"text\" /* 注释 */", "text"),
            ("\"\\u00xy\"", "\"\\u00xy\""),
            ("'ab'", "'ab'"),
        ];
        foreach (var (input, value) in cases)
            if (!Equals(evaluator.Evaluate(input, options), value))
                throw new InvalidDataException($"字面量解析错误，原始输入为 {input}。");

        VerifyCheckBoxRule();
    }

    /// <summary>用中文标识符和转义字段验证完整识别，防止从插值、非法转义、预处理指令和未闭合注释中提取有效前缀。</summary>
    private static void VerifyCheckBoxRule()
    {
        const string script = """
            using System;
            namespace FastReport
            {
                public class ReportScript
                {
                    private void OnRow(object sender, EventArgs args)
                    {
                        // C# 说明不属于指令。
                        object 原值 = Report.GetColumnValue("Flags.\u004dode");
                        string tag = 原值 == null ? "" : 原值.ToString().Trim();
                        A.Checked = tag == @"on";
                    }
                }
            }
            """;
        CheckBoxObject box = new() { Name = "A", ScriptEvents = [new() { EventName = "AfterData", Code = "OnRow" }] };
        ReportDocument report = new()
        {
            ScriptCode = script,
            DataSources = [new() { Name = "Flags", Fields = [new() { Name = "Mode" }] }],
            Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Components = [box] }] }],
        };
        if (NativeDisplayRules.Create(report) is null)
            throw new InvalidDataException("未识别完整的复选框静态规则。");

        foreach (string malformed in new[]
        {
            script + "/*", script + "\n#endif", script + "extra", script.Replace("原值", "if"),
            script.Replace("@\"on\"", "$\"on\""), script.Replace("@\"on\"", "\"\\z\""),
        })
        {
            report.ScriptCode = malformed;
            if (NativeDisplayRules.Create(report) is not null)
                throw new InvalidDataException($"错误接受了无效的静态规则 {malformed}。");
        }
    }
}

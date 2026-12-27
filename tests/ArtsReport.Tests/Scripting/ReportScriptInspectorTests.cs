using ArtsReport.Core;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>验证报表脚本静态分析器的方法提取、语法诊断、事件绑定索引与骨架生成行为。</summary>
public sealed class ReportScriptInspectorTests
{
    /// <summary>能够解析 ReportScript 内的方法、精确行号、事件绑定与缺失方法告警，且不执行任何脚本。</summary>
    [Fact]
    public void AnalyzeExtractsMethodsBindingsAndMissingHandlers()
    {
        ReportDocument report = CreateNationReport("""
            using System;
            namespace FastReport
            {
                public class ReportScript
                {
                    private void Text_Male_Check_BeforePrint(object sender, EventArgs e)
                    {
                        object raw = Report.GetColumnValue("基本信息.性别");
                        string sex = raw == null ? "" : raw.ToString().Trim();
                        CheckBox1.Checked = sex == "男";
                    }
                }
            }
            """);
        CheckBoxObject box = (CheckBoxObject)report.Pages[0].Bands[0].Components[0];
        box.ScriptEvents.Add(new ReportScriptEventBinding { EventName = "BeforePrint", Code = "Text_Male_Check_BeforePrint" });
        box.ScriptEvents.Add(new ReportScriptEventBinding { EventName = "AfterData", Code = "Missing_Handler" });

        ReportScriptAnalysis analysis = ReportScriptInspector.Analyze(report);

        Assert.True(analysis.HasScriptCode);
        Assert.Empty(analysis.SyntaxIssues);
        ReportScriptMethodInfo method = Assert.Single(analysis.Methods);
        Assert.Equal("Text_Male_Check_BeforePrint", method.Name);
        Assert.True(method.IsEventHandler);
        Assert.Equal(6, method.StartLine);
        Assert.Contains("基本信息.性别", method.SourceText);

        Assert.Equal(2, analysis.EventUsages.Count);
        Assert.True(analysis.EventUsages[0].IsResolved);
        Assert.Equal(6, analysis.EventUsages[0].MethodStartLine);
        Assert.False(analysis.EventUsages[1].IsResolved);
        Assert.Null(analysis.EventUsages[1].MethodStartLine);
    }

    /// <summary>存在 C# 语法错误时返回带行号与列号的诊断，且不会错误报告只读显示规则已识别。</summary>
    [Fact]
    public void AnalyzeReportsSyntaxErrorsWithLocations()
    {
        ReportDocument report = CreateNationReport("""
            namespace FastReport
            {
                public class ReportScript
                {
                    private void Broken(object sender, EventArgs e)
                    {
                        CheckBox1.Checked = ;
                    }
                }
            }
            """);

        ReportScriptAnalysis analysis = ReportScriptInspector.Analyze(report);

        Assert.NotEmpty(analysis.SyntaxIssues);
        Assert.Equal(7, analysis.SyntaxIssues[0].Line);
        Assert.False(analysis.RuleStatus.HasDisplayRules);
        Assert.Contains("语法错误", analysis.RuleStatus.Summary);
    }

    /// <summary>空白脚本与已有 ReportScript 均可安全插入规范方法骨架，且已存在方法不重复插入。</summary>
    [Fact]
    public void EnsureEventHandlerCreatesWrapperInsertsMethodAndIsIdempotent()
    {
        ReportScriptEditResult created = ReportScriptInspector.EnsureEventHandler(
            string.Empty,
            "CheckNation_BeforePrint",
            ReportScriptSnippetKind.SingleCheckBox,
            "基本信息.民族",
            "CheckBox1",
            matchValue: "汉族");

        Assert.True(created.Inserted);
        Assert.Contains("using ArtsReport;", created.ScriptCode);
        Assert.Contains("namespace ArtsReport.Scripts", created.ScriptCode);
        Assert.DoesNotContain("FastReport", created.ScriptCode);
        Assert.Contains("public class ReportScript", created.ScriptCode);
        Assert.Contains("Report.GetColumnValue(\"基本信息.民族\")", created.ScriptCode);
        Assert.Contains("CheckBox1.Checked = value == \"汉族\";", created.ScriptCode);
        Assert.True(created.StartLine > 1);
        Assert.True(created.SelectionLength > 0);

        ReportScriptEditResult existing = ReportScriptInspector.EnsureEventHandler(
            created.ScriptCode,
            "CheckNation_BeforePrint",
            ReportScriptSnippetKind.SingleCheckBox);

        Assert.False(existing.Inserted);
        Assert.Equal(created.ScriptCode, existing.ScriptCode);
        Assert.Equal(created.StartLine, existing.StartLine);

        ReportScriptEditResult appended = ReportScriptInspector.EnsureEventHandler(
            created.ScriptCode,
            "CheckGroup_BeforePrint",
            ReportScriptSnippetKind.SwitchCheckBoxGroup,
            "基本信息.民族",
            "CheckBox1",
            "CheckBox2",
            "回族");

        Assert.True(appended.Inserted);
        IReadOnlyList<ReportScriptMethodInfo> methods = ReportScriptInspector.ExtractMethods(appended.ScriptCode);
        Assert.Equal(2, methods.Count);
        Assert.Equal("CheckNation_BeforePrint", methods[0].Name);
        Assert.Equal("CheckGroup_BeforePrint", methods[1].Name);
    }

    /// <summary>设计器实际生成的事件无需宿主补充程序集引用，仍须显式授权才能初始化。</summary>
    /// <returns>完成授权检查和脚本编译、签名验证的任务。</returns>
    [Fact]
    public async Task GeneratedEventCompilesWithDefaultHostReferences()
    {
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(null, "Started");
        CSharpReportScriptEngine engine = new();
        ScriptExecutionOptions options = new() { RequiredEventHandlers = { edit.HandlerName } };
        await Assert.ThrowsAsync<ReportScriptException>(() => engine.ExecuteAsync(edit.ScriptCode, options));
        options.AllowScriptExecution = true;
        await engine.ExecuteAsync(edit.ScriptCode, options);
    }

    /// <summary>旧导入提示只为旧模板保留，新脚本误用旧导入应得到编译诊断。</summary>
    /// <returns>等待 Roslyn 完成授权编译并校验错误来源。</returns>
    [Fact]
    public async Task ArtsReportScriptsDoNotSilentlyIgnoreLegacyImports()
    {
        string code = ReportScriptInspector.EnsureEventHandler(null, "Started").ScriptCode;
        var error = await Assert.ThrowsAsync<ReportScriptException>(() =>
            new CSharpReportScriptEngine().ExecuteAsync("using FastReport.Utils;\n" + code, new() { AllowScriptExecution = true }));
        Assert.Contains("FastReport", error.Message);
    }

    /// <summary>两种声明按完整限定名识别，分隔符周围允许注释和空白，前后缀与大小写变化均不匹配。</summary>
    /// <param name="scriptNamespace">要在报表类外层声明的命名空间。</param>
    /// <param name="recognized">只读预览是否应接受此名称。</param>
    [Theory]
    [InlineData("ArtsReport /* 说明 */ . Scripts", true)]
    [InlineData("FastReport", true)]
    [InlineData("Other.ArtsReport.Scripts", false)]
    [InlineData("ArtsReport.Scripts.More", false)]
    [InlineData("ArtsReport.scripts", false)]
    [InlineData("FastReport.Data", false)]
    public void DisplayRulesRequireAnExactReportNamespace(string scriptNamespace, bool recognized)
    {
        string code = $"namespace {scriptNamespace} {{ public class ReportScript {{ }} }}";
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(code, "SelectNation",
            ReportScriptSnippetKind.SingleCheckBox, "基本信息.民族", "CheckBox1", matchValue: "汉族");
        ReportDocument report = CreateNationReport(edit.ScriptCode);
        report.Pages[0].Bands[0].Components[0].ScriptEvents.Add(
            new ReportScriptEventBinding { EventName = "BeforePrint", Code = edit.HandlerName });

        ReportScriptAnalysis analysis = ReportScriptInspector.Analyze(report);
        Assert.Empty(analysis.SyntaxIssues);
        Assert.Equal(recognized, analysis.RuleStatus.HasDisplayRules);
    }

    /// <summary>自动生成的单复选框模板绑定后可被只读显示规则直接识别并在无脚本权限下生效。</summary>
    [Fact]
    public void GeneratedSingleCheckBoxHandlerIsRecognizedByDisplayRules()
    {
        ReportDocument report = CreateNationReport(string.Empty);
        CheckBoxObject box = (CheckBoxObject)report.Pages[0].Bands[0].Components[0];
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(
            report.ScriptCode,
            "CheckNation_BeforePrint",
            ReportScriptSnippetKind.SingleCheckBox,
            "基本信息.民族",
            box.Name,
            matchValue: "汉族");
        report.ScriptCode = edit.ScriptCode;
        box.ScriptEvents.Add(new ReportScriptEventBinding { EventName = "BeforePrint", Code = edit.HandlerName });

        ReportScriptAnalysis analysis = ReportScriptInspector.Analyze(report);

        Assert.Empty(analysis.SyntaxIssues);
        Assert.True(analysis.RuleStatus.HasDisplayRules);
        Assert.Contains("自动生效", analysis.RuleStatus.Summary);
    }

    private static ReportDocument CreateNationReport(string scriptCode)
    {
        ReportDocument report = new()
        {
            Name = "民族测试单据",
            ScriptCode = scriptCode,
            DataSources =
            [
                new ReportDataSource
                {
                    Name = "基本信息",
                    Enabled = true,
                    Fields =
                    [
                        new ReportDataField { Name = "性别", DataType = "System.String", Enabled = true },
                        new ReportDataField { Name = "民族", DataType = "System.String", Enabled = true },
                    ],
                },
            ],
            Pages =
            [
                new ReportPage
                {
                    Name = "Page1",
                    Bands =
                    [
                        new ReportBand
                        {
                            Name = "Data1",
                            Kind = ReportBandKind.Data,
                            DataSourceName = "基本信息",
                            Height = 20,
                            Components =
                            [
                                new CheckBoxObject { Name = "CheckBox1", Width = 6, Height = 6 },
                                new CheckBoxObject { Name = "CheckBox2", Left = 10, Width = 6, Height = 6 },
                            ],
                        },
                    ],
                },
            ],
        };
        return report;
    }
}

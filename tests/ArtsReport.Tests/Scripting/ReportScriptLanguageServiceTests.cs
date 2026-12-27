using ArtsReport.Core;
using ArtsReport.Scripting.LanguageService;

namespace ArtsReport.Tests.Scripting;

/// <summary>验证本地离线 Roslyn 报表脚本语言服务的补全与悬浮提示能力。</summary>
public sealed class ReportScriptLanguageServiceTests
{
    private static ReportDocument CreateSampleReport()
    {
        ReportDocument report = new() { Name = "处方笺" };
        report.DataSources.Add(new ReportDataSource
        {
            Name = "基本信息",
            Alias = "患者基本信息",
            Enabled = true,
            Fields =
            [
                new ReportDataField { Name = "性别", DataType = "System.String", Enabled = true },
                new ReportDataField { Name = "民族", DataType = "System.String", Enabled = true },
                new ReportDataField { Name = "隐藏列", DataType = "System.String", Enabled = false },
            ]
        });
        report.DataSources.Add(new ReportDataSource
        {
            Name = "禁用表",
            Enabled = false,
            Fields = [new ReportDataField { Name = "字段A", DataType = "System.String", Enabled = true }]
        });
        report.Parameters.Add(new ReportParameter { Name = "HospitalName", DataType = "String", DefaultValue = "示例医院" });
        report.Totals.Add(new ReportTotal { Name = "DrugTotal", Expression = "[处方明细.金额]" });

        TableObject table = new() { Name = "Table1" };
        TableRow row = new();
        TableCell cell = new();
        cell.Components.Add(new CheckBoxObject { Name = "CellCheckBox" });
        row.Cells.Add(cell);
        table.Rows.Add(row);

        ReportPage page = new() { Name = "Page1" };
        page.Bands.Add(new ReportBand
        {
            Name = "Data1",
            Kind = ReportBandKind.Data,
            Height = 20,
            Components =
            [
                new CheckBoxObject { Name = "CheckBox1" },
                new TextObject { Name = "Text1", Text = "标题" },
                table
            ]
        });
        report.Pages.Add(page);
        return report;
    }

    /// <summary>输入 Report. 时提示宿主方法，且 GetColumnValue 支持光标落入引号并连续触发字段补全。</summary>
    [Fact]
    public async Task CompletesReportHostMembersAndChainsIntoFieldCompletion()
    {
        ReportDocument report = CreateSampleReport();
        string code = "namespace FastReport { public class ReportScript { void Test() { Report. } } }";
        int cursor = code.IndexOf("Report.", StringComparison.Ordinal) + "Report.".Length;

        ReportScriptCompletionResult result = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, cursor, explicitTrigger: false);
        ReportScriptCompletionItem getCol = Assert.Single(result.Items, item => item.Label == "GetColumnValue");
        Assert.Equal("GetColumnValue(\"\")", getCol.InsertText);
        Assert.Equal(-2, getCol.CursorOffsetDelta);
        Assert.True(getCol.TriggerNextCompletion);
        Assert.Contains(result.Items, item => item.Label == "GetParameterValue");
        Assert.Contains(result.Items, item => item.Label == "FindObject");
    }

    /// <summary>在 GetColumnValue、GetParameterValue、GetTotalValue 和 FindObject 引号内自动提示报表元数据。</summary>
    [Fact]
    public async Task CompletesQuotedColumnParameterTotalAndObjectNames()
    {
        ReportDocument report = CreateSampleReport();

        string colCode = "object v = Report.GetColumnValue(\"基本\");";
        int colCursor = colCode.IndexOf("基本", StringComparison.Ordinal) + 2;
        ReportScriptCompletionResult colResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, colCode, colCursor, explicitTrigger: false);
        Assert.Contains(colResult.Items, item => item.Label == "基本信息.性别");
        Assert.Contains(colResult.Items, item => item.Label == "基本信息.民族");
        Assert.DoesNotContain(colResult.Items, item => item.Label.Contains("隐藏列", StringComparison.Ordinal));
        Assert.DoesNotContain(colResult.Items, item => item.Label.Contains("禁用表", StringComparison.Ordinal));

        string paramCode = "var h = Report.GetParameterValue(\"\");";
        int paramCursor = paramCode.IndexOf("\"\"", StringComparison.Ordinal) + 1;
        ReportScriptCompletionResult paramResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, paramCode, paramCursor, explicitTrigger: false);
        Assert.Contains(paramResult.Items, item => item.Label == "HospitalName");

        string totalCode = "var t = Report.GetTotalValue(\"\");";
        int totalCursor = totalCode.IndexOf("\"\"", StringComparison.Ordinal) + 1;
        ReportScriptCompletionResult totalResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, totalCode, totalCursor, explicitTrigger: false);
        Assert.Contains(totalResult.Items, item => item.Label == "DrugTotal");

        string findCode = "var obj = Report.FindObject(\"\");";
        int findCursor = findCode.IndexOf("\"\"", StringComparison.Ordinal) + 1;
        ReportScriptCompletionResult findResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, findCode, findCursor, explicitTrigger: false);
        Assert.Contains(findResult.Items, item => item.Label == "CheckBox1");
        Assert.Contains(findResult.Items, item => item.Label == "CellCheckBox");
        Assert.Contains(findResult.Items, item => item.Label == "Data1");
        Assert.Contains(findResult.Items, item => item.Label == "Page1");
    }

    /// <summary>按报表组件真实类型与局部变量推断结果提供成员补全。</summary>
    [Fact]
    public async Task CompletesComponentMembersAndInferredLocalVariableMembers()
    {
        ReportDocument report = CreateSampleReport();
        string code = """
            namespace FastReport
            {
                public class ReportScript
                {
                    private void CheckBox1_BeforePrint(object sender, EventArgs e)
                    {
                        object raw = Report.GetColumnValue("基本信息.性别");
                        string sex = raw == null ? "" : raw.ToString().Trim();
                        CheckBox1.
                        Text1.
                        sex.
                        raw.ToString().
                    }
                }
            }
            """;

        int cbPos = code.IndexOf("CheckBox1.", StringComparison.Ordinal) + "CheckBox1.".Length;
        ReportScriptCompletionResult cbResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, cbPos, explicitTrigger: false);
        Assert.Contains(cbResult.Items, item => item.Label == "Checked");
        Assert.Contains(cbResult.Items, item => item.Label == "Visible");

        int txtPos = code.IndexOf("Text1.", StringComparison.Ordinal) + "Text1.".Length;
        ReportScriptCompletionResult txtResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, txtPos, explicitTrigger: false);
        Assert.Contains(txtResult.Items, item => item.Label == "Text");
        Assert.Contains(txtResult.Items, item => item.Label == "TextColor");

        int sexPos = code.IndexOf("sex.", StringComparison.Ordinal) + "sex.".Length;
        ReportScriptCompletionResult sexResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, sexPos, explicitTrigger: false);
        Assert.Contains(sexResult.Items, item => item.Label == "Trim");
        Assert.Contains(sexResult.Items, item => item.Label == "Contains");

        int chainPos = code.IndexOf("raw.ToString().", StringComparison.Ordinal) + "raw.ToString().".Length;
        ReportScriptCompletionResult chainResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, chainPos, explicitTrigger: false);
        Assert.Contains(chainResult.Items, item => item.Label == "Trim");
    }

    /// <summary>注释内不误弹补全，悬浮提示可准确识别组件、属性与引号内的字段路径。</summary>
    [Fact]
    public async Task SuppressesCommentCompletionAndProvidesHoverDetails()
    {
        ReportDocument report = CreateSampleReport();
        string code = """
            namespace FastReport
            {
                public class ReportScript
                {
                    private void CheckBox1_BeforePrint(object sender, EventArgs e)
                    {
                        // CheckBox1.
                        object raw = Report.GetColumnValue("基本信息.性别");
                        CheckBox1.Checked = raw != null;
                    }
                }
            }
            """;

        int commentPos = code.IndexOf("// CheckBox1.", StringComparison.Ordinal) + "// CheckBox1.".Length;
        ReportScriptCompletionResult commentResult = await LocalReportScriptLanguageService.Instance.GetCompletionsAsync(report, code, commentPos, explicitTrigger: false);
        Assert.Empty(commentResult.Items);

        int fieldPos = code.IndexOf("基本信息.性别", StringComparison.Ordinal) + 3;
        ReportScriptHoverInfo? fieldHover = await LocalReportScriptLanguageService.Instance.GetHoverAsync(report, code, fieldPos);
        Assert.NotNull(fieldHover);
        Assert.Equal("基本信息.性别", fieldHover.Title);
        Assert.Contains("已启用", fieldHover.Detail);

        int checkedPos = code.IndexOf("CheckBox1.Checked", StringComparison.Ordinal) + "CheckBox1.".Length + 2;
        ReportScriptHoverInfo? memberHover = await LocalReportScriptLanguageService.Instance.GetHoverAsync(report, code, checkedPos);
        Assert.NotNull(memberHover);
        Assert.Equal("Checked", memberHover.Title);
        Assert.Contains("复选框", memberHover.Documentation);

        int componentPos = code.IndexOf("CheckBox1.Checked", StringComparison.Ordinal) + 3;
        ReportScriptHoverInfo? compHover = await LocalReportScriptLanguageService.Instance.GetHoverAsync(report, code, componentPos);
        Assert.NotNull(compHover);
        Assert.Equal("CheckBox1", compHover.Title);
        Assert.Contains("Data1", compHover.Documentation);
    }
}

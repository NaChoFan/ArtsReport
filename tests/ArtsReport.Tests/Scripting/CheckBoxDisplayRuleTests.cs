using System.Data;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Scripting;

/// <summary>使用合成的二选一业务状态验证静态勾选规则。模板声明始终按文本读取，不创建脚本会话。</summary>
public sealed class CheckBoxDisplayRuleTests
{
    private const string Direct = """
        object raw = Report.GetColumnValue("Flags.Mode");
        string tag = raw == null ? "" : raw.ToString().Trim();
        A.Checked = tag != "on";
        B.Checked = tag == "on";
        """;

    private const string Complement = """
        object raw = Report.GetColumnValue("Flags.Mode");
        string tag = string.Empty;
        if (raw != null && raw != DBNull.Value) { tag = raw.ToString().Trim(); }
        A.Visible = B.Visible = true;
        bool active = tag == "on";
        A.Checked = active;
        B.Checked = !active;
        """;

    private const string Branches = """
        // C# 分类比较只使用本行的 Mode 值。
        object raw = Report.GetColumnValue("Flags.Mode");
        string tag = string.Empty;
        if (raw != null) { tag = raw.ToString().Trim(); }
        A.Visible = true;
        B.Visible = true;
        if (tag == "on") { A.Checked = true; B.Checked = false; }
        else if (tag == "off") { A.Checked = false; B.Checked = true; }
        else { A.Checked = false; B.Checked = true; }
        """;

    private const string BranchesWithoutVisible = """
        object raw = Report.GetColumnValue("Flags.Mode");
        string tag = raw == null ? "" : raw.ToString().Trim();
        if (tag == "on") { A.Checked = true; B.Checked = false; }
        else { A.Checked = false; B.Checked = true; }
        """;

    private const string ComplementWithoutVisible = """
        object raw = Report.GetColumnValue("Flags.Mode");
        string tag = raw == null ? "" : raw.ToString().Trim();
        bool active = tag == "on";
        A.Checked = active;
        B.Checked = !active;
        """;

    /// <summary>比较、局部布尔取反和多分支都须逐行计算，取数事件可以直接决定没有打印前事件的组件。</summary>
    /// <param name="body">允许的完整方法体。</param>
    /// <param name="expected">按行列出应选中的组件名。</param>
    [Theory]
    [InlineData(Direct, "BAAAB")]
    [InlineData(Complement, "ABBBA")]
    [InlineData(Branches, "ABBBA")]
    [InlineData(BranchesWithoutVisible, "ABBBA")]
    [InlineData(ComplementWithoutVisible, "ABBBA")]
    public async Task SelectionFollowsTheCurrentRow(string body, string expected)
    {
        using Report report = await CreateAsync(body);
        Assert.NotNull(NativeDisplayRules.Create(report.Document));
        using DataTable table = new("Flags");
        table.Columns.Add("Mode", typeof(object));
        foreach (object value in new object[] { " on ", "off", DBNull.Value, 0, "on" }) table.Rows.Add(value);
        using DataSet source = new();
        source.Tables.Add(table);
        report.RegisterData(source, "ds");
        var boxes = (await report.PrepareAsync()).Pages.SelectMany(page => page.Bands)
            .SelectMany(band => band.Components).Where(item => item.Content is CheckBoxLayoutContent).ToArray();
        Assert.Equal(10, boxes.Length);
        Assert.Equal(expected, string.Concat(boxes.Where(box => box.Content is CheckBoxLayoutContent { IsChecked: true })
            .Select(box => box.SourceName)));
        Assert.False(report.AllowScriptExecution);
        Assert.Null(report.InvokeMethod("SelectRow", []));
    }

    /// <summary>任何分支出现额外调用、变量冒用、越界写入、缺少完整赋值或事件冲突都不能提取部分规则。</summary>
    /// <param name="change">独立破坏一种受限语法或绑定条件。</param>
    [Theory]
    [InlineData("extra")]
    [InlineData("variable")]
    [InlineData("column")]
    [InlineData("after-only")]
    [InlineData("hidden")]
    [InlineData("incomplete")]
    [InlineData("target")]
    [InlineData("null-check")]
    public async Task UnprovenBindingsAreRejected(string change)
    {
        using Report report = await CreateAsync(change is "extra" or "incomplete" or "target" ? Branches : Complement);
        var document = report.Document;
        var target = Assert.IsType<CheckBoxObject>(report.FindObject("A"));
        switch (change)
        {
            case "extra": document.ScriptCode = document.ScriptCode.Replace("else {", "else { Other();", StringComparison.Ordinal); break;
            case "variable": document.ScriptCode = document.ScriptCode.Replace("!active", "!other", StringComparison.Ordinal); break;
            case "column": target.Expression = "Flags.Unrelated"; break;
            case "after-only": target.ScriptEvents.RemoveAll(binding => binding.EventName == "AfterData"); break;
            case "hidden": target.IsVisible = false; break;
            case "incomplete": document.ScriptCode = document.ScriptCode.Replace("B.Checked = true;", "", StringComparison.Ordinal); break;
            case "target": document.ScriptCode = document.ScriptCode.Replace("B.Checked = true;", "C.Checked = true;", StringComparison.Ordinal); break;
            case "null-check": document.ScriptCode = document.ScriptCode.Replace("raw != DBNull", "other != DBNull", StringComparison.Ordinal); break;
        }
        Assert.Null(NativeDisplayRules.Create(document));
    }

    /// <summary>单个复选框使用 if/else 完整分支和任意业务字段（如民族）时也能逐行计算。</summary>
    [Fact]
    public async Task SingleCheckBoxIfElseEvaluatesCustomFieldPerRow()
    {
        const string frx = """
            <Report>
              <ScriptText><![CDATA[using System;
            namespace FastReport
            {
                public class ReportScript
                {
                    private void CheckNation_BeforePrint(object sender, EventArgs e)
                    {
                        object raw = Report.GetColumnValue("基本信息.民族");
                        string nation = raw == null ? "" : raw.ToString();
                        if (nation == "汉族")
                        {
                            CheckNation.Checked = true;
                        }
                        else
                        {
                            CheckNation.Checked = false;
                        }
                    }
                }
            }
            ]]></ScriptText>
              <Dictionary>
                <TableDataSource Name="基本信息" ReferenceName="ds.基本信息" Enabled="true">
                  <Column Name="民族" DataType="System.String" />
                </TableDataSource>
              </Dictionary>
              <ReportPage Name="Page1">
                <DataBand Name="Rows" Width="150" Height="20" DataSource="基本信息">
                  <CheckBoxObject Name="CheckNation" Width="10" Height="10" BeforePrintEvent="CheckNation_BeforePrint" />
                </DataBand>
              </ReportPage>
            </Report>
            """;
        using Report report = await Report.FromStringAsync(frx, "nation.frx");
        Assert.NotNull(NativeDisplayRules.Create(report.Document));
        using DataTable table = new("基本信息");
        table.Columns.Add("民族", typeof(string));
        table.Rows.Add("汉族");
        table.Rows.Add("回族");
        table.Rows.Add("汉族");
        using DataSet ds = new();
        ds.Tables.Add(table);
        report.RegisterData(ds, "ds");

        var states = (await report.PrepareAsync()).Pages
            .SelectMany(page => page.Bands)
            .SelectMany(band => band.Components)
            .Select(item => item.Content)
            .OfType<CheckBoxLayoutContent>()
            .Select(content => content.IsChecked)
            .ToArray();

        Assert.Equal([true, false, true], states);
    }

    /// <summary>创建包含同源数据列、仅取数事件的第一项和正常双事件的第二项的可重复明细带。</summary>
    /// <param name="body">受限的条件与赋值声明，作为 XML 纯文本插入。</param>
    /// <returns>尚未准备的独立报表，由测试负责释放。</returns>
    private static Task<Report> CreateAsync(string body)
    {
        var source = XElement.Parse("""
            <Report>
              <Dictionary>
                <TableDataSource Name="Flags" ReferenceName="ds.Flags" Enabled="true">
                  <Column Name="Mode" DataType="System.Object" />
                </TableDataSource>
              </Dictionary>
              <ReportPage Name="Page1">
                <DataBand Name="Rows" Width="150" Height="25" DataSource="Flags">
                  <CheckBoxObject Name="A" Width="20" Height="20" DataColumn="Flags.Mode" AfterDataEvent="SelectRow" AfterPrintEvent="SelectRow" />
                  <CheckBoxObject Name="B" Left="36" Width="20" Height="20" BeforePrintEvent="SelectRow" AfterDataEvent="SelectRow" />
                </DataBand>
              </ReportPage>
            </Report>
            """);
        source.AddFirst(new XElement("ScriptText", "namespace FastReport { public class ReportScript { "
            + "private void SelectRow(object sender, EventArgs e) { " + body + " } } }"));
        return Report.FromStringAsync(source.ToString(), "flags.frx");
    }
}

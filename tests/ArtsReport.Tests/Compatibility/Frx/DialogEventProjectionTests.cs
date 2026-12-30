using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>独立构造表单事件，验证声明式勾选联动和未知处理器的严格拒绝边界。</summary>
public sealed class DialogEventProjectionTests
{
    private const string Template = """
        <Report ScriptLanguage="CSharp">
          <ScriptText>using System;
          namespace FastReport { public class ReportScript {
            private void Toggle(object sender, EventArgs e) { Target.Enabled = Consent.Checked; }
          } }</ScriptText>
          <DialogPage Name="Options" LoadEvent="">
            <ButtonControl Name="OK" DialogResult="OK"/>
            <CheckBoxControl Name="Consent" Checked="true" DetailControl="Target" CheckedChangedEvent="Toggle"/>
            <TextBoxControl Name="Target"/>
          </DialogPage>
        </Report>
        """;

    /// <summary>同页文本框和初始禁用的多选列表均可被普通复选框启用，保存和重开不会重复追加属性。</summary>
    /// <param name="list">是否使用绑定列的多选列表。</param>
    /// <returns>严格读写并重新加载的任务。</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnableRuleSurvivesRoundTrip(bool list)
    {
        string template = list ? Template.Replace("TextBoxControl", "CheckedListBoxControl Enabled=\"false\" DataColumn=\"Orders.Id\"") : Template;
        var report = await ReadAsync(template);
        var dialog = Assert.Single(report.Dialogs);
        Assert.Equal("true", dialog.Controls[1].Get("Checked"));
        Assert.Equal("Consent.Checked", dialog.Controls[2].Get("ArtsReport.EnableWhen"));
        using var stream = new MemoryStream();
        await new FrxReportTemplateSerializer().WriteAsync(report, stream, new());
        var reopened = await ReadAsync(Encoding.UTF8.GetString(stream.ToArray()));
        Assert.Equal(report.ScriptCode, reopened.ScriptCode);
        Assert.Single(reopened.Dialogs[0].Controls[2].Properties, property => property.Name == "ArtsReport.EnableWhen");
    }

    /// <summary>当前对话框关闭后才能决定后续表单是否可见，声明保存在尚未遍历到的目标页上。</summary>
    /// <returns>严格读取双页对话框的任务。</returns>
    [Fact]
    public async Task FormClosedControlsLaterPage()
    {
        string template = Template.Replace("EventArgs e", "FormClosedEventArgs e")
            .Replace("Target.Enabled", "Later.Visible").Replace("LoadEvent=\"\"", "FormClosedEvent=\"Toggle\"")
            .Replace(" DetailControl=\"Target\" CheckedChangedEvent=\"Toggle\"", "")
            .Replace("</Report>", """<DialogPage Name="Later"><ButtonControl Name="Next" DialogResult="OK"/></DialogPage></Report>""");
        var report = await ReadAsync(template);
        Assert.Null(report.Dialogs[0].Get("ArtsReport.VisibleWhen"));
        Assert.Equal("Consent.Checked", report.Dialogs[1].Get("ArtsReport.VisibleWhen"));
        Assert.Contains("Later.Visible = Consent.Checked;", report.ScriptCode);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(template.Replace("Later.Visible", "Options.Visible")));
    }

    /// <summary>普通二态勾选无需任何事件脚本。</summary>
    /// <returns>严格读取无脚本表单的任务。</returns>
    [Fact]
    public async Task PlainCheckDoesNotRequireScript()
    {
        var report = await ReadAsync("""
            <Report><DialogPage Name="Ask"><CheckBoxControl Name="Flag" Checked="false"/>
              <ButtonControl Name="OK" DialogResult="OK"/></DialogPage></Report>
            """);
        Assert.Equal("false", report.Dialogs.Single().Controls.First().Get("Checked"));
    }

    /// <summary>额外语句、不同签名、绑定复选框、冲突或无法确定的联动均须保留严格诊断。</summary>
    /// <param name="before">原始声明中的待替换片段。</param>
    /// <param name="after">不在白名单内的变体。</param>
    /// <returns>验证严格导入拒绝有损转换。</returns>
    [Theory]
    [InlineData("Consent.Checked;", "Consent.Checked; Other();")]
    [InlineData("Consent.Checked;", "!Consent.Checked;")]
    [InlineData("void Toggle", "void Other")]
    [InlineData("EventArgs e", "FormClosedEventArgs e")]
    [InlineData("LoadEvent=\"\"", "LoadEvent=\"Unknown\"")]
    [InlineData("Checked=\"true\"", "DataColumn=\"Items.Checked\"")]
    [InlineData("Name=\"Target\"", "Name=\"Target\" ArtsReport.EnableWhen=\"Other.Checked\"")]
    [InlineData("DetailControl=\"Target\"", "DetailControl=\"Missing\"")]
    [InlineData("TextBoxControl", "LabelControl")]
    [InlineData("CSharp", "VisualBasic")]
    public async Task UnsupportedEventsRemainStrict(string before, string after)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(Template.Replace(before, after)));
    }

    /// <summary>始终通过严格 FRX 入口读取内存模板，不执行脚本。</summary>
    /// <param name="xml">用例生成的完整模板。</param>
    /// <returns>解析后的声明式报表。</returns>
    private static async Task<ReportDocument> ReadAsync(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}

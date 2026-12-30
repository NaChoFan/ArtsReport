using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>用独立的小型合同表核对三段固定事件的安全映射，明确不可识别脚本的拒绝边界。</summary>
public sealed class FrxDetailToggleTests
{
    private const string Template = """
        <Report ScriptLanguage="CSharp">
          <ScriptText>namespace FastReport { public class ReportScript {
            private Hashtable picked = new Hashtable();
            private void Press(object sender, EventArgs e) {
              int k = int.Parse((sender as CheckBoxObject).Hyperlink.Value);
              if(picked.ContainsKey(k)) picked.Remove(k);
              else picked[k]=1;
              Report.Refresh();
            }
            private void PrepareRow(object sender, EventArgs e) {
              int id=((Int32)Report.GetColumnValue("Steps.ParentId"));
              bool show=picked.ContainsKey(id);
              Flag.Checked=!show;
              Sub.Visible=show;
              Sub.Header.Visible=show;
              Sub.Footer.Visible=show;
            }
            private void Changed(object sender, EventArgs e) { Names.Enabled=Limit.Checked; }
          } }</ScriptText>
          <Dictionary>
            <TableDataSource Name="Jobs" Enabled="true"><Column Name="Id" DataType="System.Int32"/></TableDataSource>
            <TableDataSource Name="Steps" Enabled="true">
              <Column Name="ParentId" DataType="System.Int32"/><Column Name="Hours" DataType="System.Int32"/>
              <Column Name="Calc" Alias="Cost" DataType="System.Decimal" Calculated="true" Expression="[Steps.Hours]*7"/>
            </TableDataSource>
            <Relation Name="Work" ParentDataSource="Jobs" ParentColumns="Id" ChildDataSource="Steps" ChildColumns="ParentId" Enabled="true"/>
            <Total Name="Budget" Expression="[Steps.Cost]" Evaluator="Sub" PrintOn="End"/>
          </Dictionary>
          <ReportPage Name="Page">
            <DataBand Name="Main" Height="28" DataSource="Jobs" BeforePrintEvent="PrepareRow">
              <CheckBoxObject Name="Flag" Width="20" Height="20" ClickEvent="Press" Hyperlink.Kind="Custom"
                Hyperlink.Expression="[Jobs.Id]" CheckedSymbol="Plus" UncheckedSymbol="Minus"/>
              <ChildBand Name="None" Height="24" PrintIfDatabandEmpty="true">
                <TextObject Name="Empty" Width="180" Height="24" Text="NoJobs"/>
              </ChildBand>
              <DataBand Name="Sub" Height="24" DataSource="Steps">
                <TextObject Name="Amount" Width="180" Height="24" Text="Cost=[Steps.Cost]"/>
                <DataHeaderBand Name="Begin" Height="24"><TextObject Name="Caption" Width="180" Height="24" Text="StartJob"/></DataHeaderBand>
                <DataFooterBand Name="End" Height="24"><TextObject Name="Sum" Width="180" Height="24" Text="Sum=[Budget]"/></DataFooterBand>
              </DataBand>
            </DataBand>
          </ReportPage>
          <DialogPage Name="Settings">
            <CheckedListBoxControl Name="Names" DataColumn="Jobs.Id" Enabled="false"/>
            <CheckBoxControl Name="Limit" DetailControl="Names" CheckedChangedEvent="Changed"/>
            <ButtonControl Name="OK" DialogResult="OK"/>
          </DialogPage>
        </Report>
        """;

    /// <summary>按主从关系与事件名推导声明属性。保存重开不丢失原脚本、明细开关和表单条件。</summary>
    /// <returns>由严格读写入口完成的往返任务。</returns>
    [Fact]
    public async Task ThreeEventProjectionSurvivesRoundTrip()
    {
        var original = await ReadAsync(Template);
        using var stream = new MemoryStream();
        await new FrxReportTemplateSerializer().WriteAsync(original, stream, new());
        var reopened = await ReadAsync(Encoding.UTF8.GetString(stream.ToArray()));
        Assert.Equal(original.ScriptCode, reopened.ScriptCode);
        foreach (var report in new[] { original, reopened })
        {
            var bands = Assert.Single(report.Pages).Bands;
            var check = Assert.Single(bands.SelectMany(item => item.Components).OfType<CheckBoxObject>());
            Assert.Equal("Sub", check.DetailBandName);
            Assert.Equal("Id", check.DetailKeyField);
            Assert.True(bands.Single(band => band.Name == "None").PrintIfDataBandEmpty);
            Assert.Equal("Limit.Checked", Assert.Single(report.Dialogs).Controls[0].Get("ArtsReport.EnableWhen"));
        }
    }

    /// <summary>空集占位只在主记录为空时出现。选择单个合同后按该合同明细计算金额与带小计。</summary>
    /// <returns>读取、实际渲染与复选操作的任务。</returns>
    [Fact]
    public async Task ExpandedHeaderFooterAndEmptyFallbackUseOnlyChosenRows()
    {
        const string data = """
            {"version":1,"dataSources":{"Jobs":[{"Id":8},{"Id":9}],"Steps":[
              {"ParentId":8,"Hours":2},{"ParentId":8,"Hours":3},{"ParentId":9,"Hours":5}]}}
            """;
        var state = new DesignerState();
        await state.OpenTemplateWithPreviewDataAsync(Template, "jobs.frx", data);
        Assert.Null(state.ErrorMessage);
        string start = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("NoJobs", start);
        Assert.DoesNotContain("StartJob", start);
        Assert.DoesNotContain("Sum=", start);
        const string marker = "data-arts-toggle-detail=\"";
        Assert.Contains(marker, start);
        await state.ToggleDetailAsync(start.Split(marker)[1].Split('"')[0]);
        Assert.Null(state.ErrorMessage);
        string opened = Assert.IsType<string>(state.PreviewHtml);
        Assert.Contains("StartJob", opened);
        Assert.Contains("Cost=14", opened);
        Assert.Contains("Cost=21", opened);
        Assert.DoesNotContain("Cost=35", opened);
        Assert.Contains("Sum=35", opened);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Jobs":[],"Steps":[]}}"""), state.ErrorMessage);
        string empty = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.Contains("NoJobs", empty);
        Assert.DoesNotContain(marker, empty);
    }

    /// <summary>额外语句、错误事件、错误主键、关联不一致和冲突声明均不得静默降级成可运行开关。</summary>
    /// <param name="before">预期匹配的片段。</param>
    /// <param name="after">不支持的改动。</param>
    /// <returns>严格模式读取失败的任务。</returns>
    [Theory]
    [InlineData("Report.Refresh();", "Run(); Report.Refresh();")]
    [InlineData("Remove(k)", "Remove(1)")]
    [InlineData("Sub.Footer.Visible=show", "Sub.Footer.Visible=false")]
    [InlineData("ClickEvent=\"Press\"", "ClickEvent=\"Other\"")]
    [InlineData("[Jobs.Id]", "[Jobs.Secret]")]
    [InlineData("Steps.ParentId", "Steps.Hours")]
    [InlineData("CheckedSymbol=\"Plus\"", "CheckedSymbol=\"Plus\" ArtsReport.DetailKey=\"Other\"")]
    public async Task RejectsUnrecognizedOrContradictoryScript(string before, string after)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(Template.Replace(before, after)));
    }

    /// <summary>使用严格模式，避免交互丢失被宽松导入掩盖。</summary>
    /// <param name="content">当前测试生成的模板。</param>
    /// <returns>仅通过静态识别映射后的报表模型。</returns>
    private static async Task<ReportDocument> ReadAsync(string content)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}

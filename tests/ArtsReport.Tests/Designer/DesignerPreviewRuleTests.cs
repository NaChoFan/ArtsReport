using System.Globalization;
using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Designer;

/// <summary>设计器和桌面基础准备共享只读显示规则、算术及语言资源，不要求执行模板脚本。</summary>
public sealed class DesignerPreviewRuleTests
{
    /// <summary>FRX 字典可能早于宿主注册的列。空版只保留静态勾选，显式数据只补当次实际存在且未禁用的列。</summary>
    /// <returns>验证同一模板的两种预览和未授权、禁用列的拒绝路径。</returns>
    [Fact]
    public async Task ExplicitFrxRowsCanSupplyAnUndeclaredCheckboxColumnForOneSession()
    {
        const string frx = """
            <Report>
              <ScriptText>
                namespace FastReport { public class ReportScript {
                  private void SelectMode(object sender, EventArgs e) {
                    object raw = Report.GetColumnValue("Items.Mode");
                    string mode = raw == null ? "" : raw.ToString().Trim();
                    LeftBox.Checked = mode == "L";
                    RightBox.Checked = mode == "R";
                  }
                } }
              </ScriptText>
              <Dictionary><TableDataSource Name="Items" Enabled="true"><Column Name="Label" DataType="System.String"/></TableDataSource></Dictionary>
              <ReportPage Name="Page1"><DataBand Name="Data1" Height="30" DataSource="Items">
                <CheckBoxObject Name="LeftBox" Width="18" Height="18" BeforePrintEvent="SelectMode" />
                <CheckBoxObject Name="RightBox" Left="25" Width="18" Height="18" BeforePrintEvent="SelectMode" />
                <CheckBoxObject Name="StaticBox" Left="50" Width="18" Height="18" Checked="true" />
              </DataBand></ReportPage>
            </Report>
            """;
        DesignerState state = new();
        await state.OpenTemplateAsync(frx, "options.frx");
        string before = await state.CaptureSavePointAsync();
        string blank = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Equal("☐☐☑", new string(blank.Where(c => c is '☐' or '☑').ToArray()));
        const string rows = """{"version":1,"dataSources":{"Items":[{"Mode":"L"},{"Mode":"R"}]}}""";
        Assert.True(await state.ApplyPreviewDataAsync(rows));
        string actual = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Equal("☑☐☑☐☑☑", new string(actual.Where(c => c is '☐' or '☑').ToArray()));
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.Null(NativeDisplayRules.Create(state.Report));
        Assert.Null(NativeDisplayRules.CreateForPreview(state.Report, new ReportExecutionContext()));
        var context = await ArtsReport.Data.ReportPreviewData.Parse(state.Report, rows).ResolveAsync(state.Report);
        state.Report.DataSources.Single().Fields.Add(new ReportDataField { Name = "Mode", Enabled = false });
        Assert.Null(NativeDisplayRules.CreateForPreview(state.Report, context));
    }

    /// <summary>直接导入 FRX 时使用默认中文页码。只有声明双遍后才统计总页数。普通 JSON 仍走自动统计。</summary>
    /// <param name="doublePass">原生报表是否声明双遍。</param>
    /// <param name="total">旧入口最终遍可以读取的总页数。</param>
    /// <returns>核对原生、普通 JSON 和显式旧宿主三种预览的异步任务。</returns>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task PageFormatAndPassPolicyFollowThePreviewHost(bool doublePass, int total)
    {
        string template = $"""
            <Report DoublePass="{(doublePass ? "true" : "false")}">
              <ReportPage Name="Main">
                <DataBand Name="Rows" Height="113.4" RowCount="1">
                  <TextObject Name="Number" Text="[PageN]" Height="37.8" Width="529.2"/>
                  <TextObject Name="Both" Text="[PageNofM]" Top="37.8" Height="37.8" Width="529.2"/>
                  <TextObject Name="Amount" Text="[FormatNumber(12.5, 2)]" Top="75.6" Height="37.8" Width="529.2"/>
                </DataBand>
              </ReportPage>
            </Report>
            """;
        DesignerState state = new();
        await state.OpenTemplateAsync(template, "test.frx");
        Assert.Null(state.ErrorMessage);
        string native = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains($"第1页共{total}页", native);
        Assert.Contains(12.5.ToString("N2", CultureInfo.CurrentCulture), native);
        string content = await state.SaveJsonAsync();
        await state.OpenJsonAsync(content);
        Assert.Contains("Page 1 of 1", await state.PreviewHtmlAsync());
        state.SetHostPageNumbers(new NativePageNumberFormats("CURRENT-{0}", "TOTAL-{0}/{1}"));
        Assert.Null(state.PreviewHtml);
        string hosted = await state.PreviewHtmlAsync();
        Assert.Contains("CURRENT-1", hosted);
        Assert.Contains($"TOTAL-1/{total}", hosted);
        Assert.Equal(content, await state.SaveJsonAsync());
    }

    /// <summary>使用仓库合成的盘点声明和显式临时数据，验证内嵌复选框及小计。更换数据后重新绑定规则。</summary>
    /// <returns>读取合成样例并在内存生成预览的任务。</returns>
    [Fact]
    public async Task StaticDeclarationsBindToCurrentPreviewDataWithoutChangingScript()
    {
        string frx = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "display-rules.frx"));
        DesignerState state = new();
        const string first = """{"version":1,"dataSources":{"Stock":[{"Zone":"East","Amount":12.25,"Mode":"out","Grade":"AA"}]}}""";
        const string next = """{"version":1,"dataSources":{"Stock":[{"Zone":"West","Amount":6,"Mode":"in","Grade":"BB"}]}}""";
        await state.OpenTemplateWithPreviewDataAsync(frx, "preview.frx", first);
        Assert.Null(state.ErrorMessage);
        string script = state.Report.ScriptCode;
        string preview = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("未匹配", preview);
        string amount = 12.25m.ToString("0.00", CultureInfo.CurrentCulture);
        Assert.Contains(amount, preview);
        Assert.Equal("☐☑☑☐☐☐", new string(preview.Where(c => c is '☐' or '☑').ToArray()));
        Assert.True(await state.ApplyPreviewDataAsync(next));
        string changed = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.DoesNotContain(amount, changed);
        Assert.Equal("☑☐☐☑☐☐", new string(changed.Where(c => c is '☐' or '☑').ToArray()));
        Assert.Equal(script, state.Report.ScriptCode);
    }
}

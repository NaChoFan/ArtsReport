using ArtsReport.Tests.Fixtures;
using System.Net;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Scripting;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证设计器中查看、定位、新建与编辑报表 C# 脚本及实时预览的完整工作流。</summary>
public sealed class DesignerScriptEditorTests
{
    private const string SampleFrx = """
        <Report ScriptLanguage="CSharp">
          <ScriptText><![CDATA[using System;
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
        ]]></ScriptText>
          <Dictionary>
            <TableDataSource Name="基本信息" ReferenceName="基本信息" Enabled="true">
              <Column Name="性别" DataType="System.String" />
              <Column Name="民族" DataType="System.String" />
            </TableDataSource>
          </Dictionary>
          <ReportPage Name="Page1">
            <DataBand Name="Data1" Width="180" Height="20" DataSource="基本信息">
              <CheckBoxObject Name="CheckBox1" Width="10" Height="10" BeforePrintEvent="Text_Male_Check_BeforePrint" AfterPrintEvent="Text_Male_Check_BeforePrint" />
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>选中绑定了事件的复选框时，属性面板应直接展示方法预览、AfterData 与跳转入口，并能定位到脚本代码视图。</summary>
    [Fact]
    public async Task SelectingCheckBoxShowsBoundScriptPreviewAndOpensScriptEditor()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(SampleFrx, "prescription.frx");
        Assert.Null(state.ErrorMessage);
        CheckBoxObject checkBox = Assert.IsType<CheckBoxObject>(state.Report.Pages[0].Bands[0].Components[0]);
        state.SelectComponent(checkBox);

        string inspectorHtml = await RenderAsync<PropertyInspector>(state);
        Assert.Contains("Text_Male_Check_BeforePrint", inspectorHtml);
        Assert.Contains("AfterData", inspectorHtml);
        Assert.Contains("查看代码", inspectorHtml);
        Assert.Contains("基本信息.性别", inspectorHtml);
        Assert.Contains("打开脚本编辑器", inspectorHtml);

        state.OpenScriptEditor("Text_Male_Check_BeforePrint");
        Assert.True(state.IsScriptEditorOpen);
        Assert.Equal("Text_Male_Check_BeforePrint", state.FocusedScriptMethod);
        Assert.Equal(6, state.ScriptFocusLine);
        Assert.True(state.ScriptSelectionLength > 0);

        string canvasHtml = await RenderAsync<ReportCanvas>(state);
        Assert.Contains("script-workspace", canvasHtml);
        Assert.Contains("Text_Male_Check_BeforePrint", canvasHtml);
        Assert.Contains("预览已识别", canvasHtml);
        Assert.Contains("code-tab active", canvasHtml);

        state.SelectPage(state.Report.Pages[0]);
        Assert.False(state.IsScriptEditorOpen);
    }

    /// <summary>在设计器中修改脚本为按民族字段判断后，预览立即生效，且撤销与 FRX 往返保持一致。</summary>
    [Fact]
    public async Task EditingScriptForDifferentFieldUpdatesPreviewAndSupportsUndo()
    {
        const string previewData = """{"version":1,"dataSources":{"基本信息":[{"性别":"男","民族":"回族"},{"性别":"女","民族":"汉族"}]}}""";
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(SampleFrx, "prescription.frx", previewData);
        Assert.Null(state.ErrorMessage);

        string beforePreview = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Equal("☑☐", new string(beforePreview.Where(c => c is '☐' or '☑').ToArray()));

        string updatedScript = state.Report.ScriptCode
            .Replace("基本信息.性别", "基本信息.民族", StringComparison.Ordinal)
            .Replace("\"男\"", "\"汉族\"", StringComparison.Ordinal);
        state.UpdateReportScriptCode(updatedScript);

        string afterPreview = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Equal("☐☑", new string(afterPreview.Where(c => c is '☐' or '☑').ToArray()));

        string savedFrx = await state.SaveTemplateAsync("nation.frx");
        Assert.Contains("基本信息.民族", savedFrx);
        Assert.Contains("\"汉族\"", savedFrx);

        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(savedFrx, "nation.frx");
        Assert.Equal(updatedScript, reopened.Report.ScriptCode);
        reopened.EnsureAndOpenReportEvent(isFinishEvent: false);
        Assert.Contains("namespace FastReport", reopened.Report.ScriptCode);
        Assert.DoesNotContain("ArtsReport.Scripts", reopened.Report.ScriptCode);
        Assert.Equal(2, reopened.GetScriptAnalysis().Methods.Count);

        await state.UndoAsync();
        Assert.Contains("基本信息.性别", state.Report.ScriptCode);
    }

    /// <summary>没有脚本的 FRX 使用新声明，保存后重新加载仍能按两行不同的数据勾选，且不会引入旧命名空间。</summary>
    /// <returns>完成设计器生成、保存、重新绑定与 HTML 预览检查的任务。</returns>
    [Fact]
    public async Task FirstScriptUsesArtsReportAndPreviewsAfterFrxRoundTrip()
    {
        const string rows = """{"version":1,"dataSources":{"基本信息":[{"性别":"男"},{"性别":"女"}]}}""";
        XDocument template = XDocument.Parse(SampleFrx);
        template.Root!.Element("ScriptText")!.Remove();
        XElement box = template.Descendants("CheckBoxObject").Single();
        box.Attribute("BeforePrintEvent")!.Remove();
        box.Attribute("AfterPrintEvent")!.Remove();
        DesignerState state = new();
        await state.OpenTemplateAsync(template.ToString(), "blank.frx");
        Assert.Null(state.ErrorMessage);
        state.SelectComponent(state.Report.Pages[0].Bands[0].Components[0]);
        state.InsertScriptTemplate(ReportScriptSnippetKind.SingleCheckBox, "基本信息.性别", "男");
        string code = state.Report.ScriptCode;
        Assert.Contains("namespace ArtsReport.Scripts", code);
        Assert.DoesNotContain("FastReport", code);

        DesignerState reopened = new();
        await reopened.OpenTemplateWithPreviewDataAsync(await state.SaveTemplateAsync("new.frx"), "new.frx", rows);
        Assert.Null(reopened.ErrorMessage);
        Assert.Equal(code.ReplaceLineEndings("\n"), reopened.Report.ScriptCode.ReplaceLineEndings("\n"));
        Assert.True(reopened.GetScriptAnalysis().RuleStatus.HasDisplayRules);
        string preview = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Equal("☑☐", new string(preview.Where(c => c is '☐' or '☑').ToArray()));
    }

    /// <summary>为未绑定事件的复选框一键生成脚本处理器时，应自动创建标准骨架、绑定事件并打开代码编辑器。</summary>
    [Fact]
    public async Task EnsureAndOpenComponentEventGeneratesHandlerAndBindsComponent()
    {
        DesignerState state = new();
        state.Report.DataSources[0].Name = "基本信息";
        state.Report.DataSources[0].Fields.Add(new ReportDataField { Name = "民族", DataType = "System.String", Enabled = true });
        state.AddCheckBox();
        CheckBoxObject checkBox = Assert.IsType<CheckBoxObject>(state.SelectedComponent);

        state.EnsureAndOpenComponentEvent(checkBox, "BeforePrint", ReportScriptSnippetKind.SingleCheckBox);

        string expectedHandler = $"{checkBox.Name}_BeforePrint";
        Assert.True(state.IsScriptEditorOpen);
        Assert.Equal(expectedHandler, DesignerState.GetComponentScriptEventCode(checkBox, "BeforePrint"));
        Assert.Contains("namespace ArtsReport.Scripts", state.Report.ScriptCode);
        Assert.DoesNotContain("FastReport", state.Report.ScriptCode);
        Assert.Contains($"private void {expectedHandler}(object sender, EventArgs e)", state.Report.ScriptCode);
        Assert.Contains("基本信息.民族", state.Report.ScriptCode);
        Assert.Empty(state.GetScriptAnalysis().SyntaxIssues);

        string shellHtml = await RenderAsync<DesignerShell>(state);
        Assert.DoesNotContain(">脚本代码<", shellHtml);
        Assert.Contains("报表设置", shellHtml);
        Assert.Contains("report-settings-dialog", shellHtml);
        string canvasHtml = await RenderAsync<ReportCanvas>(state);
        Assert.Contains("code-tab", canvasHtml);
    }

    /// <summary>表格单元格内嵌复选框在属性面板中也能查看和跳转脚本事件。</summary>
    [Fact]
    public async Task CellEmbeddedCheckBoxRendersScriptEventEditor()
    {
        string frx = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "display-rules.frx"));
        DesignerState state = new();
        await state.OpenTemplateAsync(frx, "display-rules.frx");
        TableObject table = Assert.IsType<TableObject>(state.Report.Pages[0].Bands[0].Components[0]);
        TableCell cell = table.Rows[0].Cells[0];
        CheckBoxObject inbound = Assert.IsType<CheckBoxObject>(cell.Components[0]);
        state.SelectCellObject(table, cell, inbound);

        string html = await RenderAsync<PropertyInspector>(state);
        Assert.Contains("MarkMode", html);
        Assert.Contains("查看代码", html);
        Assert.Contains("Stock.Mode", html);
    }

    /// <summary>选中整页时，属性面板「脚本」分类也应提供脚本编辑器入口、概况说明与方法快捷跳转。</summary>
    [Fact]
    public async Task SelectingPageShowsReportScriptSummaryAndEditorEntry()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(SampleFrx, "prescription.frx");
        Assert.Null(state.ErrorMessage);
        state.SelectPage(state.Report.Pages[0]);

        string withScriptHtml = await RenderAsync<PropertyInspector>(state);
        Assert.Contains("data-property-category=\"script\"", withScriptHtml);
        Assert.Contains("打开脚本编辑器", withScriptHtml);
        Assert.Contains("共 1 个方法、2 处事件绑定", withScriptHtml);
        Assert.Contains("Text_Male_Check_BeforePrint", withScriptHtml);
        Assert.Contains("第 6 行", withScriptHtml);

        DesignerState blankState = new();
        blankState.SelectPage(blankState.Report.Pages[0]);
        string blankHtml = await RenderAsync<PropertyInspector>(blankState);
        Assert.Contains("data-property-category=\"script\"", blankHtml);
        Assert.Contains("打开脚本编辑器", blankHtml);
        Assert.Contains("当前模板尚未编写 C# 脚本", blankHtml);
    }

    /// <summary>独立「报表设置」模态对话框应提供四大分类导航，且打开报表设置不会清空画布当前页面。</summary>
    [Fact]
    public async Task ReportSettingsDialogRendersCategorizedModalAndPreservesCanvasPage()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(SampleFrx, "prescription.frx");
        Assert.Null(state.ErrorMessage);
        ReportPage activePage = Assert.Single(state.Report.Pages);
        state.SelectPage(activePage);

        string dialogHtml = await RenderAsync<ReportSettingsDialog>(state);
        Assert.Contains("report-settings-dialog", dialogHtml);
        Assert.Contains("基本信息", dialogHtml);
        Assert.Contains("运行与脚本", dialogHtml);
        Assert.Contains("数据与连接", dialogHtml);
        Assert.Contains("全局样式", dialogHtml);
        Assert.Contains("报表名称", dialogHtml);
        Assert.DoesNotContain("Greenplum 查询构造器", dialogHtml);
        Assert.Contains("默认打印机", dialogHtml);
        Assert.Contains("留空使用系统默认打印机", dialogHtml);
        Assert.Contains("本次指定的打印机优先", dialogHtml);
        Assert.Same(activePage, state.SelectedPage);

        // 从结构树手动选中报表根节点时，画布也应给出清晰返回引导而非空白灰屏。
        state.SelectReport();
        string emptyCanvasHtml = await RenderAsync<ReportCanvas>(state);
        Assert.Contains("canvas-report-selected-hint", emptyCanvasHtml);
        Assert.Contains("返回画布（Page1）", emptyCanvasHtml);
    }

    /// <summary>报表默认队列可独立编辑、撤销、重做，也能在重新打开模板后清空。全程无需打印设备。</summary>
    /// <param name="fileName">由设计器保存与重新打开的模板文件名，决定读写格式。</param>
    [Theory]
    [InlineData("票据.artsreport.json")]
    [InlineData("票据.xml")]
    [InlineData("票据.frx")]
    public async Task ReportPrinterSettingSurvivesHistoryAndCanBeClearedAfterReopening(string fileName)
    {
        const string printer = @"\\office\财务 A&B";
        DesignerState state = new();
        state.UpdateDefaultPrinterName($"  {printer}  ");
        state.UpdateDefaultPrinterName(printer);
        Assert.True(state.HasUnsavedChanges);
        Assert.Equal(printer, state.Report.DefaultPrinterName);
        await state.UndoAsync();
        Assert.Null(state.Report.DefaultPrinterName);
        await state.RedoAsync();
        Assert.Equal(printer, state.Report.DefaultPrinterName);

        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(await state.SaveTemplateAsync(fileName), fileName);
        Assert.Null(reopened.ErrorMessage);
        Assert.Equal(printer, reopened.Report.DefaultPrinterName);
        Assert.Contains($"value=\"{printer}\"", await RenderAsync<ReportSettingsDialog>(reopened));
        reopened.UpdateDefaultPrinterName("   ");
        Assert.Null(reopened.Report.DefaultPrinterName);
        await state.OpenTemplateAsync(await reopened.SaveTemplateAsync(fileName), fileName);
        Assert.Null(state.ErrorMessage);
        Assert.Null(state.Report.DefaultPrinterName);
    }

    /// <summary>脚本代码模板改为向导弹窗：工具栏不再平铺神秘按钮，向导提供清晰场景卡片、目标复选框选择与实时 C# 源码预览。</summary>
    [Fact]
    public async Task ScriptSnippetDialogProvidesClearScenariosLivePreviewAndTargetedBinding()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(SampleFrx, "prescription.frx");
        Assert.Null(state.ErrorMessage);
        state.Report.Pages[0].Bands[0].Components.Add(new CheckBoxObject { Name = "CheckBox2", Text = "女" });
        state.OpenScriptEditor();

        string editorHtml = await RenderAsync<ReportScriptEditor>(state);
        Assert.Contains("插入代码模板…", editorHtml);
        Assert.DoesNotContain("＋ 单框判断", editorHtml);
        Assert.DoesNotContain("＋ 互斥两项", editorHtml);
        Assert.Contains("script-snippet-dialog", editorHtml);
        Assert.Contains("单复选框条件勾选", editorHtml);
        Assert.Contains("两个复选框互斥二选一", editorHtml);
        Assert.Contains("多复选框分支选择", editorHtml);
        Assert.Contains("即将插入的 C# 代码预览", editorHtml);

        string preview = ReportScriptInspector.PreviewEventHandler(
            "CheckSex_BeforePrint",
            ReportScriptSnippetKind.MutualCheckBoxPair,
            "基本信息.性别",
            "CheckBox1",
            "CheckBox2",
            "男");
        Assert.Contains("CheckBox1.Checked = value == \"男\";", preview);
        Assert.Contains("CheckBox2.Checked = value != \"男\";", preview);

        state.InsertScriptTemplate(
            ReportScriptSnippetKind.MutualCheckBoxPair,
            "CheckSex_BeforePrint",
            "基本信息.性别",
            "CheckBox1",
            "CheckBox2",
            "男",
            bindPrimaryBeforePrint: true);

        Assert.Contains("private void CheckSex_BeforePrint(object sender, EventArgs e)", state.Report.ScriptCode);
        Assert.Contains("CheckBox2.Checked = value != \"男\";", state.Report.ScriptCode);
        CheckBoxObject box1 = Assert.IsType<CheckBoxObject>(state.Report.Pages[0].Bands[0].Components[0]);
        CheckBoxObject box2 = Assert.IsType<CheckBoxObject>(state.Report.Pages[0].Bands[0].Components[1]);
        Assert.Equal("CheckSex_BeforePrint", DesignerState.GetComponentScriptEventCode(box1, "BeforePrint"));
        Assert.Equal("CheckSex_BeforePrint", DesignerState.GetComponentScriptEventCode(box2, "BeforePrint"));
    }

    /// <summary>设置类问题提供编辑入口，画布问题提供直接定位和可操作的中文修正建议。</summary>
    /// <returns>使用生产设计器静态渲染检查校验列表的任务。</returns>
    [Fact]
    public async Task ValidationPanelOffersBothCanvasAndSettingsActions()
    {
        DesignerState state = new();
        state.NewBlankReport();
        state.Report.DataSources.Add(new ReportDataSource { Name = "Sales/Items", ConnectionName = "MissingConnection" });
        state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data).DataSourceName = "MissingTable";
        state.ValidateReport();
        string html = await RenderAsync<DesignerShell>(state);
        Assert.Contains("错误 · 打开设置", html);
        Assert.Contains("错误 · 定位", html);
        Assert.Contains("为此数据源选择已有连接", html);
        Assert.Contains("在报表带属性中重新选择数据源", html);
        Assert.Contains("数据源/Sales/Items", html);
        state.NewBlankReport();
        Assert.Empty(state.ValidationIssues);
    }

    private static async Task<string> RenderAsync<TComponent>(DesignerState state) where TComponent : IComponent
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>()
            .BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<TComponent>(ParameterView.Empty)).ToHtmlString()));
    }
}

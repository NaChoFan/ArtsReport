using ArtsReport.Tests.Fixtures;
using System.Net;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>验证设计器从 FRX 读取的数据带绑定、预览行作用域及模板和会话数据的隔离。</summary>
public sealed class DesignerDataBandFieldsTests
{
    private const string FileName = "data-band-fields.frx";

    /// <summary>桌面宿主可通过内容自动识别 FRX。设计草稿须显示源名，不能改写宿主原模型或将下一份旧 JSON 也当作 FRX。</summary>
    /// <returns>两次加载、传输设计草稿和真实预览的任务。</returns>
    [Fact]
    public async Task HostDraftQualifiesFrxFieldsWithoutChangingLegacyJson()
    {
        using var host = await ArtsReport.Integration.Report.FromStringAsync(LoadSample().ToString());
        string original = await host.SaveToStringAsync();
        var designer = await DesignerRegisteredSchemaTests.OpenActualDraftAsync(host);
        Assert.Equal("[处方明细.药品名称]", DrugName(designer).Expression);
        Assert.Equal(original, await host.SaveToStringAsync());
        await AssertPreviewAsync(designer, "DEMO-001", "示例药品甲", "示例药品乙");

        await host.LoadFromStringAsync(original);
        var legacy = await DesignerRegisteredSchemaTests.OpenActualDraftAsync(host);
        Assert.Equal("[Fields.药品名称]", DrugName(legacy).Expression);
        await AssertPreviewAsync(legacy, "DEMO-001", "示例药品甲", "示例药品乙");

        static TextObject DrugName(DesignerState state) => Assert.IsType<TextObject>(
            state.Report.Pages[0].Bands.Single(band => band.Name == "Data1").Components[0]);
    }

    /// <summary>选中明细文本时应能直接看到当前行来源，数据面板同步标明绑定项；页眉的显式字段不应显示明细提示。</summary>
    /// <returns>验证真实设计器组件渲染和选择切换的任务。</returns>
    [Fact]
    public async Task CanvasInspectorAndPaletteShowTheSameBinding()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        var bands = Assert.Single(state.Report.Pages).Bands;
        var data = Assert.Single(bands, band => band.Kind == ReportBandKind.Data);
        state.SelectComponent(data.Components[0]);
        string html = await RenderShellAsync(state);
        Assert.Contains("class=\"band-row-source\">处方明细</small>", html);
        Assert.Contains("Data1 · 取自「处方明细」当前行", html);
        Assert.Contains("field-source-bound-badge\" aria-label=\"Data1 当前数据源\">当前表</span>", html);
        Assert.DoesNotContain("field-source-bind", html);
        state.SelectComponent(bands[0].Components.Single(item => item.Name == "Number"));
        Assert.DoesNotContain("field-binding-link", await RenderShellAsync(state));
        Assert.False(state.HasUnsavedChanges);
    }

    /// <summary>验证 DataBand 属性面板按通用/数据/布局/脚本语义分组，且文本对齐状态在功能区正确高亮。</summary>
    /// <returns>验证静态渲染分组结构和对齐状态反馈的任务。</returns>
    [Fact]
    public async Task BandPropertiesAreGroupedByCategoryAndTextAlignmentReflectsSelection()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        var data = Assert.Single(state.Report.Pages[0].Bands, band => band.Kind == ReportBandKind.Data);
        state.SelectBand(data);
        string bandHtml = await RenderShellAsync(state);
        Assert.Contains("data-property-category=\"general\" open><summary>基本</summary>", bandHtml);
        Assert.Contains("data-property-category=\"data\" open><summary>数据与排序</summary>", bandHtml);
        Assert.Contains("data-property-category=\"layout\" open><summary>尺寸与分页", bandHtml);
        Assert.Contains("data-property-category=\"script\"", bandHtml);

        var text = Assert.IsType<TextObject>(data.Components[0]);
        state.SelectComponent(text);
        state.SetSelectedTextHorizontalAlignment(TextHorizontalAlignment.Right);
        state.SetSelectedTextVerticalAlignment(TextVerticalAlignment.Bottom);
        Assert.Equal(TextHorizontalAlignment.Right, state.SelectedTextHorizontalAlignment);
        Assert.Equal(TextVerticalAlignment.Bottom, state.SelectedTextVerticalAlignment);
        string textHtml = await RenderShellAsync(state);
        Assert.Contains("title=\"文本右对齐\" aria-label=\"文本右对齐\" aria-pressed=\"true\"", textHtml);
        Assert.Contains("title=\"文本底部对齐\" aria-label=\"文本底部对齐\" aria-pressed=\"true\"", textHtml);
        Assert.Contains("title=\"文本左对齐\" aria-label=\"文本左对齐\" aria-pressed=\"false\"", textHtml);
    }

    /// <summary>更换数据带来源仅改变当前行，已指定的字段来源保持不变。解除和切换分别可撤销，未知、禁用和别名不能作为有效内部名。</summary>
    /// <returns>验证下拉框内容、撤销及两张表中同名字段实际取值的任务。</returns>
    [Fact]
    public async Task ChangingAndClearingBindingAreUndoableWithoutRewritingFields()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        var data = Assert.Single(state.Report.Pages[0].Bands, band => band.Kind == ReportBandKind.Data);
        data.Components.RemoveAt(1);
        state.Report.DataSources[0].Alias = "主表";
        state.Report.DataSources.Add(new() { Name = "停用源", Enabled = false });
        state.SelectBand(data);
        string html = await RenderShellAsync(state);
        Assert.Contains("<select aria-label=\"Data1 数据源\"", html);
        Assert.Contains("主表 (基本信息)", html);
        Assert.Contains("停用源（已禁用）", html);
        state.ChangeSelectedDataBandSource("主表");
        state.ChangeSelectedDataBandSource("停用源");
        Assert.Equal("处方明细", data.DataSourceName);
        state.ChangeSelectedDataBandSource("基本信息");
        Assert.Equal("[处方明细.药品名称]", Assert.IsType<TextObject>(data.Components[0]).Expression);
        await AssertPreviewAsync(state, "DEMO-001", "示例药品甲");
        state.ChangeSelectedDataBandSource("");
        Assert.Null(data.DataSourceName);
        Assert.Contains("未绑定数据源", await RenderShellAsync(state));
        await state.UndoAsync();
        Assert.Equal("基本信息", state.SelectedBand?.DataSourceName);
        await state.UndoAsync();
        Assert.Equal("处方明细", state.SelectedBand?.DataSourceName);
        await AssertPreviewAsync(state, "DEMO-001", "示例药品甲", "示例药品乙");
    }

    /// <summary>失效引用仍须可见，混排文字只检查真实表达式，禁用表达式和引号内的 Fields 不参与提示。</summary>
    /// <returns>验证失效源的画布、属性及混排提示的任务。</returns>
    [Fact]
    public async Task MissingSourceRemainsVisibleAndOnlyActiveReferencesGetHints()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        var data = Assert.Single(state.Report.Pages[0].Bands, band => band.Kind == ReportBandKind.Data);
        data.DataSourceName = "已删除的明细";
        state.SelectBand(data);
        Assert.Contains("已删除的明细（未定义）", await RenderShellAsync(state));
        var text = Assert.IsType<TextObject>(data.Components[0]);
        state.SelectComponent(text);
        text.Expression = null;
        text.Text = "规格 [Fields.规格]";
        Assert.Contains("已删除的明细（未定义）", state.GetSelectedTextFieldBinding());
        text.AllowExpressions = false;
        Assert.Null(state.GetSelectedTextFieldBinding());
        text.AllowExpressions = true;
        text.Expression = "\"[Fields.规格]\"";
        Assert.Null(state.GetSelectedTextFieldBinding());
        Assert.Equal("已删除的明细", data.DataSourceName);
    }

    /// <summary>按当前选中对象静态渲染整套工作区，验证画布、属性和数据面板使用一致的源名。</summary>
    /// <param name="state">已导入模板并选定目标的设计器状态。</param>
    /// <returns>已解码的工作区 HTML，不执行浏览器脚本。</returns>
    private static async Task<string> RenderShellAsync(DesignerState state)
    {
        using var services = new ServiceCollection().AddLogging().AddSingleton(state)
            .AddSingleton<IJSRuntime, NoOpJavaScript>().BuildServiceProvider();
        await using HtmlRenderer renderer = new(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<DesignerShell>(ParameterView.Empty)).ToHtmlString()));
    }

    /// <summary>打开和另存均使用原生表名，重开后页眉仍独立取值。</summary>
    /// <returns>完成模板导入、两次 HTML 预览及中间 FRX 往返检查的任务。</returns>
    [Fact]
    public async Task BoundFieldsReadEachDetailRowAndKeepTheirSourceAcrossFrxSave()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        Assert.Null(state.ErrorMessage);
        var bands = Assert.Single(state.Report.Pages).Bands;
        var data = Assert.Single(bands, band => band.Name == "Data1");
        Assert.Equal("处方明细", data.DataSourceName);
        var name = Assert.IsType<TextObject>(Assert.Single(data.Components, item => item.Name == "Text27"));
        Assert.Equal("[处方明细.药品名称]", name.Expression);
        var header = Assert.Single(bands, band => band.Kind == ReportBandKind.PageHeader);
        var number = Assert.IsType<TextObject>(Assert.Single(header.Components, item => item.Name == "Number"));
        Assert.Equal("[基本信息.处方编号]", number.Expression);
        string[] expected = ["DEMO-001", "示例药品甲", "样品盒装", "示例药品乙", "样品袋装"];
        await AssertPreviewAsync(state, expected);

        string saved = await state.SaveTemplateAsync(FileName);
        Assert.Null(state.ErrorMessage);
        var savedBand = Assert.Single(XDocument.Parse(saved.TrimStart('\uFEFF')).Descendants("DataBand"));
        Assert.Equal("处方明细", (string?)savedBand.Attribute("DataSource"));
        Assert.Equal(["[处方明细.药品名称]", "[处方明细.规格]"],
            savedBand.Elements("TextObject").Select(element => (string?)element.Attribute("Text")));

        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, FileName);
        Assert.Null(reopened.ErrorMessage);
        await AssertPreviewAsync(reopened, expected);
    }

    /// <summary>从明细带拖字段到页脚时按落点生成显式表名。页脚不绑定行源，分别读取独立表首行和本页最后一条明细。</summary>
    /// <returns>验证两次拖放以及 FRX 另存重开前后页脚输出的任务。</returns>
    [Fact]
    public async Task DroppingFieldsOnFooterUsesNamedSourcesAndLastPrintedRowAcrossFrxSave()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        Assert.Null(state.ErrorMessage);
        var page = Assert.Single(state.Report.Pages);
        page.Settings.Height = 100; // 为新页脚预留纸面，确保两行明细在同一页。
        var data = Assert.Single(page.Bands, band => band.Name == "Data1");
        var footer = Assert.IsType<ReportBand>(state.AddBand(ReportBandKind.PageFooter));
        var info = Assert.Single(state.Report.DataSources, source => source.Name == "基本信息");
        var details = Assert.Single(state.Report.DataSources, source => source.Name == "处方明细");
        state.SelectBand(data);
        state.BeginDataFieldDrag(info, Assert.Single(info.Fields, field => field.Name == "处方编号"));
        state.DropDataField(footer, 0, 0);
        state.SelectBand(data);
        state.BeginDataFieldDrag(details, Assert.Single(details.Fields, field => field.Name == "药品名称"));
        state.DropDataField(footer, 50, 0);
        Assert.Null(state.ErrorMessage);

        foreach (var version in new[] { state, await ReopenFrxAsync(state) })
        {
            var target = Assert.Single(version.Report.Pages[0].Bands, band => band.Kind == ReportBandKind.PageFooter);
            Assert.Null(target.DataSourceName);
            Assert.Equal(["[基本信息.处方编号]", "[处方明细.药品名称]"], target.Components.Cast<TextObject>().Select(text => text.Expression));
            var bands = await ReadPreviewBandsAsync(version);
            Assert.Equal(4, bands.Length);
            Assert.Contains("DEMO-001", bands[^1]);
            Assert.Contains("示例药品乙", bands[^1]);
            Assert.DoesNotContain("示例药品甲", bands[^1]);
        }
    }

    /// <summary>向已绑定的明细带拖入独立表同名字段时保留原行源，显式读取独立表首行，不干扰原有明细逐行取值。</summary>
    /// <returns>验证拖入字段的作用域、每条明细的实际输出及 FRX 往返结果的任务。</returns>
    [Fact]
    public async Task DroppingOtherSourceFieldKeepsDetailBindingAndRepeatsIndependentValueAcrossFrxSave()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        Assert.Null(state.ErrorMessage);
        var page = Assert.Single(state.Report.Pages);
        page.Settings.Width = 175; // 在规格列右侧留出新增字段的位置。
        var data = Assert.Single(page.Bands, band => band.Name == "Data1");
        var info = Assert.Single(state.Report.DataSources, source => source.Name == "基本信息");
        // 让两张表的行数相同，防止按明细序号错误地同步推进独立表。
        info.Source = """
            [{"处方编号":"DEMO-001","药品名称":"页眉占位药名"},{"处方编号":"DEMO-002","药品名称":"独立表第二行"}]
            """;
        state.SelectBand(data);
        state.BeginDataFieldDrag(info, Assert.Single(info.Fields, field => field.Name == "药品名称"));
        state.DropDataField(data, 105, 0);
        Assert.Null(state.ErrorMessage);

        foreach (var version in new[] { state, await ReopenFrxAsync(state) })
        {
            var target = Assert.Single(version.Report.Pages[0].Bands, band => band.Name == "Data1");
            Assert.Equal("处方明细", target.DataSourceName);
            Assert.Equal(["[处方明细.药品名称]", "[处方明细.规格]", "[基本信息.药品名称]"],
                target.Components.Cast<TextObject>().Select(text => text.Expression));
            var bands = await ReadPreviewBandsAsync(version);
            Assert.Equal(3, bands.Length);
            Assert.Contains("示例药品甲", bands[1]);
            Assert.Contains("样品盒装", bands[1]);
            Assert.Contains("示例药品乙", bands[2]);
            Assert.Contains("样品袋装", bands[2]);
            Assert.All(bands.Skip(1), band => Assert.Contains("页眉占位药名", band));
        }
    }

    /// <summary>按关联读取父表时以当前明细键匹配，独立表引用仍读首行。反向排列主表记录以排除按序号碰巧对齐。</summary>
    /// <returns>验证两行明细关联结果和 FRX 保存重开结果的任务。</returns>
    [Fact]
    public async Task ExplicitRelationFollowsCurrentDetailKeyInsteadOfIndependentFirstRow()
    {
        DesignerState state = new();
        await state.OpenTemplateAsync(LoadSample().ToString(), FileName);
        Assert.Null(state.ErrorMessage);
        var info = state.Report.FindDataSource("基本信息")!;
        var details = state.Report.FindDataSource("处方明细")!;
        info.Fields.Add(new() { Name = "编号" });
        details.Fields.Add(new() { Name = "编号" });
        info.Source = """[{"编号":"B","处方编号":"RX-B"},{"编号":"A","处方编号":"RX-A"}]""";
        details.Source = """[{"编号":"A","药品名称":"示例药品甲"},{"编号":"B","药品名称":"示例药品乙"}]""";
        state.Report.DataRelations.Add(new ReportDataRelation
        {
            Name = "处方关联", ParentDataSourceName = info.Name, ChildDataSourceName = details.Name,
            ParentColumns = "编号", ChildColumns = "编号",
        });
        var data = Assert.Single(state.Report.Pages[0].Bands, band => band.Name == "Data1");
        Assert.IsType<TextObject>(data.Components[1]).Expression = "[Fields.基本信息.处方编号]";
        foreach (var version in new[] { state, await ReopenFrxAsync(state) })
        {
            var bands = await ReadPreviewBandsAsync(version);
            Assert.Equal(3, bands.Length);
            Assert.Contains("RX-B", bands[0]);
            Assert.Contains("RX-A", bands[1]);
            Assert.Contains("RX-B", bands[2]);
        }
    }

    /// <summary>以 FRX 格式另存，再用全新设计器读取，防止旧模型掩盖序列化时丢失的绑定。</summary>
    /// <param name="state">已完成字段拖放的设计器状态。</param>
    /// <returns>仅依赖另存模板重建的设计器状态。</returns>
    private static async Task<DesignerState> ReopenFrxAsync(DesignerState state)
    {
        string saved = await state.SaveTemplateAsync(FileName);
        Assert.Null(state.ErrorMessage);
        DesignerState reopened = new();
        await reopened.OpenTemplateAsync(saved, FileName);
        Assert.Null(reopened.ErrorMessage);
        return reopened;
    }

    /// <summary>按实际输出的报表带分隔预览 HTML，避免把页眉或相邻明细中的同值误认为当前带已经正确取值。</summary>
    /// <param name="state">待生成预览的设计器状态。</param>
    /// <returns>按打印顺序排列的带内容，省略首个带之前的文档头。</returns>
    private static async Task<string[]> ReadPreviewBandsAsync(DesignerState state)
    {
        string html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        return html.Split("<div class=\"report-band\"", StringSplitOptions.None)[1..];
    }

    /// <summary>仅有字典的 FRX 允许查看版式，导出仍列出缺少记录的对象源。接收实际数据后不能沿用占位行。</summary>
    /// <returns>完成版式预览、导出检查、会话预览和保存点对比的任务。</returns>
    [Fact]
    public async Task DictionaryOnlyFrxPreviewsLayoutAndAcceptsTemporaryRows()
    {
        var sample = LoadSample();
        sample.Descendants("BusinessObjectDataSource").Attributes("ArtsReport.InlineJson").Remove();
        sample.Root!.Element("Dictionary")!.Add(new XElement("BusinessObjectDataSource",
            new XAttribute("Name", "停用源"), new XAttribute("Enabled", false)));
        DesignerState state = new();
        await state.OpenTemplateAsync(sample.ToString(), FileName);
        Assert.Null(state.ErrorMessage);
        string before = await state.CaptureSavePointAsync();
        string[] bands = await ReadPreviewBandsAsync(state);
        Assert.True(state.IsLayoutOnlyPreview);
        Assert.Contains("未载入业务数据", state.StatusMessage);
        Assert.Equal(2, bands.Length);
        Assert.Contains("处方编号", bands[0]);
        Assert.DoesNotContain("[处方明细.", bands[1]);
        Assert.False(state.RequiresPreviewData);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        Assert.Empty(await state.ExportCsvDataUrlAsync());
        Assert.Contains("基本信息", state.ErrorMessage);
        Assert.Contains("处方明细", state.ErrorMessage);
        Assert.Contains("宿主", state.ErrorMessage);
        Assert.DoesNotContain("停用源", state.ErrorMessage);

        const string rows = """
            {"version":1,"dataSources":{
              "基本信息":[{"处方编号":"SESSION-001","药品名称":"页眉占位药名"}],
              "处方明细":[{"药品名称":"SESSION-ITEM1","规格":"SESSION-BOX"},{"药品名称":"SESSION-ITEM2","规格":"SESSION-BAG"}]
            }}
            """;
        Assert.True(await state.ApplyPreviewDataAsync(rows));
        Assert.Null(state.PreviewHtml);
        Assert.False(state.IsLayoutOnlyPreview);
        await AssertPreviewAsync(state, "SESSION-001", "SESSION-ITEM1", "SESSION-BOX", "SESSION-ITEM2", "SESSION-BAG");
        Assert.False(state.HasUnsavedChanges);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        string saved = await state.SaveTemplateAsync(FileName);
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("SESSION-", saved);
        Assert.DoesNotContain("ArtsReport.InlineJson", saved);
        state.RevokePreviewData();
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.Contains("授权已失效", state.ErrorMessage);
    }

    /// <summary>空字典占位时保留可收缩文本的行距。宿主明确提供空字段后，仍执行真实的收缩规则。</summary>
    /// <returns>比较固定行高、占位行和实际空字段的 HTML 布局。</returns>
    [Fact]
    public async Task LayoutPreviewPreservesEmptyTextHeightWithoutChangingRealRows()
    {
        const string frx = """
            <Report>
              <Dictionary><TableDataSource Name="Items" Enabled="true"><Column Name="Value" DataType="System.String"/></TableDataSource></Dictionary>
              <ReportPage Name="Page1"><DataBand Name="Rows" Height="75.6" DataSource="Items">
                <TextObject Name="Label" Width="100" Height="18.9" Text="第一行"/>
                <TextObject Name="ValueBox" Left="110" Width="100" Height="18.9" CanShrink="true" Text="[Items.Value]"/>
                <TextObject Name="NextLabel" Top="28.35" Width="100" Height="18.9" Text="第二行"/>
              </DataBand></ReportPage>
            </Report>
            """;
        DesignerState state = new();
        await state.OpenTemplateAsync(frx.Replace("CanShrink=\"true\"", "CanShrink=\"false\"", StringComparison.Ordinal), "fixed.frx");
        string fixedBand = Assert.Single(await ReadPreviewBandsAsync(state));
        await state.OpenTemplateAsync(frx, "shrink.frx");
        Assert.Equal(fixedBand, Assert.Single(await ReadPreviewBandsAsync(state)));
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Items":[{"Value":""}]}}"""));
        Assert.NotEqual(fixedBand, Assert.Single(await ReadPreviewBandsAsync(state)));
        Assert.False(state.IsLayoutOnlyPreview);
    }

    /// <summary>断打、混合数据源及普通 JSON 模板仍要求显式提供对象数据，不借版式预览读取其他来源。</summary>
    /// <returns>分别验证三种不能创建空行的预览请求。</returns>
    [Fact]
    public async Task LayoutPreviewCannotBeUsedForContinuationMixedSourcesOrJson()
    {
        var sample = LoadSample();
        var sources = sample.Descendants("BusinessObjectDataSource").ToArray();
        sources[0].Attribute("ArtsReport.InlineJson")!.Remove();
        DesignerState state = new();
        await state.OpenTemplateAsync(sample.ToString(), FileName);
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.Contains("基本信息", state.ErrorMessage);

        sources[1].Attribute("ArtsReport.InlineJson")!.Remove();
        await state.OpenTemplateAsync(sample.ToString(), FileName);
        state.SetContinuation(new PrintContinuation { StartRow = 2, RowHeightMillimeters = 5 });
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.Contains("缺少预览数据", state.ErrorMessage);
        await state.OpenJsonAsync(await state.SaveJsonAsync());
        Assert.Null(state.Continuation);
        Assert.Empty(await state.PreviewHtmlAsync());
        Assert.Contains("缺少预览数据", state.ErrorMessage);
    }

    /// <summary>每次从测试输出目录重新读取合成样例，避免移除内联值影响其他用例。</summary>
    /// <returns>可独立调整字典的 FRX 文档。</returns>
    private static XDocument LoadSample() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", FileName));

    /// <summary>按显示顺序核对页眉和两行明细，同名的页眉药品列不得混入正文。</summary>
    /// <param name="state">已打开样例且具备预览数据的设计器。</param>
    /// <param name="expected">预期依次且仅出现一次的各字段值。</param>
    /// <returns>完成真实 HTML 预览及取值检查的任务。</returns>
    private static async Task AssertPreviewAsync(DesignerState state, params string[] expected)
    {
        string html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("页眉占位药名", html);
        int previous = -1;
        foreach (string value in expected)
        {
            int index = html.IndexOf(value, StringComparison.Ordinal);
            Assert.True(index > previous, $"预览缺少字段值或顺序错误：{value}");
            Assert.Equal(index, html.LastIndexOf(value, StringComparison.Ordinal));
            previous = index;
        }
    }
}

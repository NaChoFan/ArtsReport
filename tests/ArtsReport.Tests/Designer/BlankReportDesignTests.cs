using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.State.Wizard;
using ArtsReport.Integration;
using ArtsReport.Tests.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Designer;

/// <summary>从“新建空白”开始，直接调用界面命令搭建新报表。全过程只读回自己生成的模板。</summary>
public sealed class BlankReportDesignTests
{
    private const string Rows = """
        [{"Region":"East","Product":"Ink","Amount":13},{"Region":"East","Product":"Paper","Amount":5},{"Region":"West","Product":"Board","Amount":7}]
        """;
    private const string Preview = """{"version":1,"dataSources":{"Orders":""" + Rows + "}}";
    private readonly LayoutPrintRecorder _printer = new();

    /// <summary>手工建表、分组、金额小计、多选和日期页、文字输入、保存重开后向隔离打印服务投递报表布局。</summary>
    /// <param name="extension">三种设计格式，文件名只用于选择序列化器。</param>
    /// <returns>完整设计、验证、预览和打印任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task CreatesGroupedOrdersWithInputsFromEmptyDocument(string extension)
    {
        var state = CreateOrders();
        var draft = new ReportWizardModel(state.Report)
        {
            Title = "Order list", GroupBy = "Region", Sum = "Amount", ReplaceBlank = true,
        };
        Assert.Empty(state.ApplyWizard(draft));
        var page = state.AddDialog();
        state.EditDialogProperty(page, "Text", "Order options");
        var label = state.AddDialogControl(page, "LabelControl")!;
        state.EditDialogProperty(label, "Text", "Select regions");
        var regions = state.AddDialogControl(page, "CheckedListBoxControl")!;
        state.EditDialogProperty(regions, "DataColumn", "Orders.Region");
        var second = state.AddDialog();
        var text = state.AddDialogControl(second, "TextBoxControl")!;
        state.EditDialogProperty(text, "Text", "Branch");
        var date = state.AddDialogControl(second, "DateTimePickerControl")!;
        state.EditDialogProperty(date, "Value", "2026-12-01");
        state.AddBand(ReportBandKind.ReportTitle);
        state.AddText();
        var caption = Assert.IsType<TextObject>(state.SelectedComponent);
        state.UpdateComponentInlineText(caption, $"Store=[{text.InputPath()}]");
        Assert.True(await state.ApplyPreviewDataAsync(Preview), state.ErrorMessage);
        Assert.Equal(["East", "West"], await state.GetDialogItemsAsync(regions));
        var values = new Dictionary<string, string> { [regions.InputPath()!] = "East", [text.InputPath()!] = "North" };
        string preview = WebUtility.HtmlDecode(await state.PreviewHtmlWithInputsAsync(values));
        Assert.Contains("Store=North", preview);
        Assert.Contains("Ink", preview);
        Assert.Contains("Paper", preview);
        Assert.DoesNotContain("Board", preview);
        Assert.Contains("小计 18", preview);
        string name = "mine." + extension;
        string saved = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("North", saved);
        Assert.DoesNotContain("Paper\"", saved);
        var reopened = new DesignerState();
        await reopened.OpenTemplateWithPreviewDataAsync(saved, name, Preview);
        Assert.Null(reopened.ErrorMessage);
        Assert.Empty(reopened.ImportDiagnostics);
        Assert.Equal(2, reopened.Report.Dialogs.Count);
        Assert.Contains("Store=Branch", await reopened.PreviewHtmlAsync());
        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(saved, name);
        report.RegisterJsonData("Orders", Rows);
        report.SetParameter(regions.InputPath()!, "East");
        var layout = await report.PrepareAsync();
        Assert.NotEmpty(layout.Pages);
        Assert.NotEmpty(await report.RenderPageAsync(layout, 0));
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        Assert.Equal("离线", _printer.SingleJob.Options.PrinterName);
    }

    /// <summary>两个输入对同列形成区间，字典改名后保持绑定；删除及移动页面和控件均可撤销。</summary>
    /// <returns>验证设计器操作和实际筛选结果的任务。</returns>
    [Fact]
    public async Task RangeStaysBoundAfterRenameAndUndo()
    {
        var state = CreateOrders();
        var page = state.AddDialog();
        var start = state.AddDialogControl(page, "TextBoxControl")!;
        var end = state.AddDialogControl(page, "TextBoxControl")!;
        foreach (var control in new[] { start, end }) state.EditDialogProperty(control, "DataColumn", "Orders.Amount");
        state.EditDialogProperty(start, "FilterOperation", "GreaterThanOrEqual");
        state.EditDialogProperty(end, "FilterOperation", "LessThanOrEqual");
        state.EditDialogProperty(start, "Text", "6");
        state.EditDialogProperty(end, "Text", "9");
        state.ChangeDialogOrder(end, -1);
        Assert.Same(end, page.Controls[0]);
        var source = state.Report.DataSources.Single();
        state.UpdateDataFieldName(source, source.Fields.Last(), "Price");
        state.UpdateDataSourceName(source, "Data");
        Assert.Equal("Data.Price", end.Get("DataColumn"));
        state.ChangeDialogOrder(page, null);
        Assert.Empty(state.Report.Dialogs);
        await state.UndoAsync();
        Assert.Equal("Data.Price", state.Report.Dialogs.Single().Controls[0].Get("DataColumn"));
        var draft = new ReportWizardModel(state.Report) { ReplaceBlank = true };
        Assert.Empty(state.ApplyWizard(draft));
        Assert.True(await state.ApplyPreviewDataAsync(Preview.Replace("Orders", "Data").Replace("Amount", "Price")));
        string html = await state.PreviewHtmlAsync();
        Assert.Contains("Board", html);
        Assert.DoesNotContain("Paper", html);
        Assert.DoesNotContain("Ink", html);
    }

    /// <summary>在主带上直接选择关系追加明细，验证主从关联、无关行隔离及设计器保存重开。</summary>
    /// <returns>从建表到按订单输出的异步验证。</returns>
    [Fact]
    public async Task DetailCommandBindsOnlyChildrenOfCurrentOrder()
    {
        var state = CreateOrders();
        var orders = state.Report.DataSources.Single();
        state.AddDataSource();
        var lines = state.Report.DataSources.Last();
        state.UpdateDataSourceName(lines, "Lines");
        state.UpdateDataSourceKind(lines, ReportDataSourceKind.Object);
        foreach (var key in new[] { "Item", "Note" })
        {
            state.AddDataField(lines);
            state.UpdateDataFieldName(lines, lines.Fields.Last(), key);
        }
        state.AddDataRelation();
        var relation = state.Report.DataRelations.Single();
        state.UpdateDataRelation(relation, item =>
        {
            item.ParentDataSourceName = "Orders";
            item.ChildDataSourceName = "Lines";
            item.ParentColumns = "Product";
            item.ChildColumns = "Item";
        });
        var parent = state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        state.SelectBand(parent);
        state.ChangeSelectedDataBandSource("Orders");
        state.AddDataFieldText(orders, orders.Fields[1]);
        state.SelectBand(parent);
        var detail = state.AddDetailBand(Assert.Single(state.DetailRelations(parent)));
        Assert.NotNull(detail);
        Assert.Equal(parent.Name, detail.ParentBandName);
        Assert.Equal("Lines", detail.DataSourceName);
        Assert.Equal(relation.Name, detail.RelationName);
        state.AddDataFieldText(lines, lines.Fields[1]);
        const string items = """[{"Item":"Paper","Note":"BlueNote"},{"Item":"Ink","Note":"RedNote"},{"Item":"Other","Note":"UnknownNote"}]""";
        string saved = await state.SaveTemplateAsync("detail.frx");
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(saved, "detail.frx", Preview[..^2] + ",\"Lines\":" + items + "}}");
        Assert.Null(copy.ErrorMessage);
        string html = await copy.PreviewHtmlAsync();
        Assert.Contains("BlueNote", html);
        Assert.Contains("RedNote", html);
        Assert.True(html.IndexOf("RedNote", StringComparison.Ordinal) < html.IndexOf("BlueNote", StringComparison.Ordinal));
        Assert.DoesNotContain("UnknownNote", html);
        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(saved, "detail.frx");
        report.RegisterJsonData("Orders", Rows);
        report.RegisterJsonData("Lines", items);
        await report.PrepareAsync();
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        Assert.Equal("离线", _printer.SingleJob.Options.PrinterName);
    }

    /// <summary>使用工具栏逐个插入原生组件并移动尺寸，校验布局、可编辑类型、首页和打印内容。</summary>
    /// <returns>从空白画布到打印的完整任务。</returns>
    [Fact]
    public async Task ToolbarBuildsPrintableComponentsOnBlankPage()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        state.SelectBand(state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data));
        state.UpdateSelectedBandHeight(215);
        Action[] insert = [state.AddText, state.AddRichText, state.AddCellularText, state.AddZipCode,
            state.AddBarcode, state.AddCheckBox, state.AddShape, state.AddDigitalSignature, state.AddMap, state.AddLine];
        for (int i = 0; i < insert.Length; i++)
        {
            insert[i]();
            var component = state.SelectedComponent!;
            state.UpdateComponentBounds(component, 5 + i % 2 * 90, 4 + i / 2 * 40, 74, component is LineObject ? 0 : 32);
        }
        var original = state.SelectedBand!.Components.Select(item => item.GetType()).ToArray();
        Assert.Equal(insert.Length, original.Length);
        var saved = await state.SaveTemplateAsync("objects.frx");
        var copy = new DesignerState();
        await copy.OpenTemplateAsync(saved, "objects.frx");
        Assert.Empty(copy.ImportDiagnostics);
        Assert.Equal(original, copy.Report.Pages.Single().Bands.SelectMany(b => b.Components).Select(item => item.GetType()));
        var preview = await copy.PreviewHtmlAsync();
        Assert.Contains("<polygon", preview);
        Assert.Contains("123456", preview);
        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(saved, "objects.frx");
        var layout = await report.PrepareAsync();
        Assert.NotEmpty(await report.RenderPageAsync(layout, 0));
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        Assert.Equal("离线", _printer.SingleJob.Options.PrinterName);
    }

    /// <summary>在空白报表搭建联动表单，未勾选时禁用的范围条件和隐藏页不能参与明细筛选。</summary>
    /// <returns>核对重新打开后的两种输入、联动引用以及撤销任务。</returns>
    [Fact]
    public async Task ToggleCanEnableFilterAndRevealNextDialog()
    {
        var state = CreateOrders();
        Assert.Empty(state.ApplyWizard(new ReportWizardModel(state.Report) { ReplaceBlank = true }));
        var first = state.AddDialog();
        var toggle = state.AddDialogControl(first, "CheckBoxControl")!;
        var start = state.AddDialogControl(first, "TextBoxControl")!;
        state.EditDialogProperty(start, "ArtsReport.EnableWhen", toggle.InputPath()!);
        state.EditDialogProperty(start, "Text", "6");
        state.EditDialogProperty(start, "DataColumn", "Orders.Amount");
        state.EditDialogProperty(start, "FilterOperation", "GreaterThanOrEqual");
        var second = state.AddDialog();
        state.EditDialogProperty(second, "ArtsReport.VisibleWhen", toggle.InputPath()!);
        var end = state.AddDialogControl(second, "TextBoxControl")!;
        state.EditDialogProperty(end, "DataColumn", "Orders.Amount");
        state.EditDialogProperty(end, "Text", "9");
        state.EditDialogProperty(end, "FilterOperation", "LessThanOrEqual");
        state.AddBand(ReportBandKind.ReportTitle);
        state.AddText();
        state.UpdateComponentInlineText(state.SelectedComponent!, $"Filter=[{start.Name}.Enabled] Page=[{second.Name}.Visible]");
        var saved = await state.SaveTemplateAsync("toggle.frx");
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(saved, "toggle.frx", Preview);
        Assert.Empty(copy.ImportDiagnostics);
        string all = await copy.PreviewHtmlAsync();
        Assert.Contains("Filter=False Page=False", all);
        Assert.Contains("Ink", all);
        Assert.Contains("Paper", all);
        string filtered = await copy.PreviewHtmlWithInputsAsync(new Dictionary<string, string> { [toggle.InputPath()!] = "true" });
        Assert.Contains("Filter=True Page=True", filtered);
        Assert.Contains("Board", filtered);
        Assert.DoesNotContain("Ink", filtered);
        Assert.DoesNotContain("Paper", filtered);
        state.ChangeDialogOrder(toggle, null);
        Assert.Null(second.Get("ArtsReport.VisibleWhen"));
        await state.UndoAsync();
        Assert.Equal(toggle.InputPath(), state.Report.Dialogs.Last().Get("ArtsReport.VisibleWhen"));
    }

    /// <summary>使用本项目设计器从零生成可交互的区域销售清单。显式启用演示输出时，在测试产物目录留存三种格式、数据和 PDF。</summary>
    /// <returns>完整运行经过保存重开的报表，核对分组结果与未勾选区域隔离。</returns>
    [Fact]
    public async Task RegionalSalesSampleIsBuiltOnlyWithDesignerCommands()
    {
        const string data = """
            [{"Region":"华东","Product":"桌面收纳盒","Amount":168},{"Region":"华东","Product":"便携阅读灯","Amount":329},
             {"Region":"华东","Product":"无线键盘","Amount":615},{"Region":"华南","Product":"档案文件夹","Amount":126},
             {"Region":"华南","Product":"彩色索引贴","Amount":75},{"Region":"华南","Product":"旅行笔记本","Amount":285},
             {"Region":"西南","Product":"手账礼盒","Amount":398},{"Region":"西南","Product":"标签打印机","Amount":680},
             {"Region":"西南","Product":"斜纹书袋","Amount":142}]
            """;
        const string envelope = """{"version":1,"dataSources":{"Orders":""" + data + "}}";
        var state = CreateOrders();
        state.UpdateReportName("区域销售明细");
        string[] titles = ["销售区域", "商品名称", "订单金额（元）"];
        var source = state.Report.DataSources.Single();
        for (int i = 0; i < titles.Length; i++)
        {
            string title = titles[i];
            state.UpdateDataField(source.Fields[i], field => field.DisplayName = title);
        }
        var draft = new ReportWizardModel(state.Report)
        {
            Title = "区域销售明细", GroupBy = "Region", Sum = "Amount", ReplaceBlank = true,
        };
        Assert.Empty(state.ApplyWizard(draft));
        var page = state.AddDialog();
        state.EditDialogProperty(page, "Text", "选择销售区域");
        var label = state.AddDialogControl(page, "LabelControl")!;
        state.EditDialogProperty(label, "Text", "请勾选要查看的区域，可多选。");
        var regions = state.AddDialogControl(page, "CheckedListBoxControl")!;
        state.EditDialogProperty(regions, "DataColumn", "Orders.Region");
        state.AddBand(ReportBandKind.ReportSummary);
        state.AddText();
        state.UpdateComponentInlineText(state.SelectedComponent!, "艺报表    /    演示数据    ·    金额单位为人民币元");
        state.UpdateComponentBounds(state.SelectedComponent!, 0, 4, 180, 8);
        state.SetSelectedFontSize(9);
        state.SetSelectedForeground("#496680");
        string frx = await state.SaveTemplateAsync("sales.frx");
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(frx, "sales.frx", envelope);
        Assert.Null(copy.ErrorMessage);
        string selected = WebUtility.HtmlDecode(await copy.PreviewHtmlWithInputsAsync(
            new Dictionary<string, string> { [regions.InputPath()!] = "华南" }));
        Assert.Contains("小计 486", selected);
        Assert.DoesNotContain("无线键盘", selected);
        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(frx, "sales.frx");
        report.RegisterJsonData("Orders", data);
        var layout = await report.PrepareAsync();
        Assert.Single(layout.Pages);
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        if (Environment.GetEnvironmentVariable("ARTSREPORT_WRITE_DESIGN_SAMPLE") != "1") return;
        string output = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "blank-design")).FullName;
        foreach (string format in new[] { "frx", "json", "xml" })
            await File.WriteAllTextAsync(Path.Combine(output, "sales." + format), await state.SaveTemplateAsync("sales." + format));
        await File.WriteAllTextAsync(Path.Combine(output, "sales.preview.json"), envelope);
        await File.WriteAllBytesAsync(Path.Combine(output, "sales.png"), await report.RenderPageAsync(layout, 0));
        await File.WriteAllBytesAsync(Path.Combine(output, "sales.pdf"), (await report.RenderPreparedAsync(RenderFormat.Pdf)).Content);
    }

    /// <summary>严格从空白开始，只通过设计器的增删改命令建立数据字典。</summary>
    /// <returns>含三个字段、无组件、无运行记录的新草稿。</returns>
    private static DesignerState CreateOrders()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        Assert.Empty(state.Report.DataSources);
        Assert.Empty(state.Report.Dialogs);
        Assert.Empty(state.Report.Pages.Single().Bands.SelectMany(band => band.Components));
        Assert.True(state.CanUseBlankPage);
        state.AddDataSource();
        var source = state.Report.DataSources.Single();
        state.UpdateDataSourceName(source, "Orders");
        state.UpdateDataSourceKind(source, ReportDataSourceKind.Object);
        foreach (string key in new[] { "Region", "Product", "Amount" })
        {
            state.AddDataField(source);
            var field = source.Fields.Last();
            state.UpdateDataFieldName(source, field, key);
            state.UpdateDataField(field, item => { item.DisplayName = key; item.DataType = key == "Amount" ? "System.Decimal" : "System.String"; });
        }
        return state;
    }
}

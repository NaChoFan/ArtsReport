using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Tests.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Designer;

/// <summary>从空白模板建立仓库与货架级联下拉，逐步核对候选、数据带筛选、序列化和离线打印。</summary>
public sealed class DesignerCascadeTests
{
    private const string Warehouses = """
        [{"Id":"W1","Area":"Harbor"},{"Id":"W2","Area":"Forest"},{"Id":"W3","Area":"Harbor"}]
        """;
    private const string Shelves = """
        [{"Warehouse":"W1","Slot":"BayRed","Label":"ParcelAlpha"},
         {"Warehouse":"W2","Slot":"BayRed","Label":"ParcelBeta"},
         {"Warehouse":"W1","Slot":"BayRed","Label":"ParcelGamma"},
         {"Warehouse":"W3","Slot":"BayGreen","Label":"ParcelDelta"},
         {"Warehouse":"W2","Slot":"BayBlue","Label":"ParcelEpsilon"},
         {"Warehouse":"Other","Slot":"BayUnused","Label":"ParcelOrphan"}]
        """;
    private const string Preview = """{"version":1,"dataSources":{"Warehouses":""" + Warehouses + ",\"Shelves\":" + Shelves + "}}";
    private readonly LayoutPrintRecorder _printer = new();

    /// <summary>真实设计命令创建两个下拉框，撤销并重做级联绑定。验证多个主键对应相同显示名时能取齐从项，父级变化后候选即时更新。</summary>
    /// <param name="extension">用于选择序列化器的设计文件扩展名。</param>
    /// <returns>完成保存、重开、带参数预览和离线打印校验的任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task CascadingChoicesDrivePreviewAndOfflinePrint(string extension)
    {
        DesignerState state = CreateWarehouseReport();
        var (master, detail) = Inputs(state);
        Assert.Equal(detail.Name, master.Get("DetailControl"));
        await state.UndoAsync();
        Assert.True(string.IsNullOrEmpty(Inputs(state).Master.Get("DetailControl")));
        await state.RedoAsync();
        (master, detail) = Inputs(state);
        Assert.Equal(detail.Name, master.Get("DetailControl"));
        Assert.Equal(master.Name + ".Text", master.InputPath());
        Assert.Equal(detail.Name + ".Text", detail.InputPath());
        Assert.True(await state.ApplyPreviewDataAsync(Preview), state.ErrorMessage);

        var inputs = new Dictionary<string, string>();
        Assert.Equal(["Harbor", "Forest"], await state.GetDialogItemsAsync(master, inputs));
        Assert.Empty(await state.GetDialogItemsAsync(detail, inputs));
        inputs[master.InputPath()!] = "Harbor";
        Assert.Equal(["BayRed", "BayGreen"], await state.GetDialogItemsAsync(detail, inputs));
        inputs[detail.InputPath()!] = "BayGreen";
        inputs[master.InputPath()!] = "Forest";
        Assert.Equal(["BayRed", "BayBlue"], await state.GetDialogItemsAsync(detail, inputs));
        inputs[master.InputPath()!] = "";
        Assert.Empty(await state.GetDialogItemsAsync(detail, inputs));
        inputs[master.InputPath()!] = "Harbor";
        inputs[detail.InputPath()!] = "BayRed";

        string name = "warehouse." + extension;
        string preview = WebUtility.HtmlDecode(await state.PreviewHtmlWithInputsAsync(inputs));
        Assert.Null(state.ErrorMessage);
        AssertHarborRed(preview);
        state.SetDialogDefaults(inputs);
        string saved = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("Harbor", saved);
        Assert.DoesNotContain("BayRed", saved);
        Assert.DoesNotContain("ParcelAlpha", saved);
        var reopened = new DesignerState();
        await reopened.OpenTemplateWithPreviewDataAsync(saved, name, Preview);
        Assert.Null(reopened.ErrorMessage);
        Assert.Empty(reopened.ImportDiagnostics);
        var (restoredMaster, restoredDetail) = Inputs(reopened);
        Assert.Equal(restoredDetail.Name, restoredMaster.Get("DetailControl"));
        Assert.Equal("Warehouses.Area", restoredMaster.Get("DataColumn"));
        Assert.Equal("Shelves.Slot", restoredDetail.Get("DataColumn"));
        Assert.Empty(await reopened.GetDialogItemsAsync(restoredDetail, new Dictionary<string, string>()));
        Assert.Equal(["BayRed", "BayGreen"], await reopened.GetDialogItemsAsync(restoredDetail, inputs));
        AssertHarborRed(WebUtility.HtmlDecode(await reopened.PreviewHtmlWithInputsAsync(inputs)));
        string all = await reopened.PreviewHtmlAsync();
        Assert.Contains("ParcelBeta", all);
        Assert.Contains("ParcelDelta", all);
        Assert.DoesNotContain("ParcelOrphan", all);
        Assert.False(reopened.HasUnsavedChanges);

        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(saved, name);
        report.RegisterJsonData("Warehouses", Warehouses);
        report.RegisterJsonData("Shelves", Shelves);
        foreach (var (path, value) in inputs) report.SetParameter(path, value);
        var layout = await report.PrepareAsync();
        Assert.NotEmpty(layout.Pages);
        var output = await report.RenderPreparedAsync(RenderFormat.Html);
        AssertHarborRed(WebUtility.HtmlDecode(Encoding.UTF8.GetString(output.Content)));
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        AssertHarborRed(_printer.Text);
    }

    /// <summary>主控件关闭自动筛选时不限制主带，选择明细后仍排除其他主记录下的同名货架。缺失主项的从项输入不能出报表。</summary>
    /// <returns>主控件筛选开关的设计、重开与预览任务。</returns>
    [Fact]
    public async Task MasterCanLimitChoicesWithoutFilteringParentRows()
    {
        var state = CreateWarehouseReport();
        var (master, detail) = Inputs(state);
        state.EditDialogProperty(master, "AutoFilter", "false");
        string saved = await state.SaveTemplateAsync("choices.frx");
        Assert.Null(state.ErrorMessage);
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(saved, "choices.frx", Preview);
        Assert.Null(copy.ErrorMessage);
        (master, detail) = Inputs(copy);
        Assert.Equal("false", master.Get("AutoFilter"));
        var inputs = new Dictionary<string, string> { [master.InputPath()!] = "Forest" };
        Assert.Equal(["BayRed", "BayBlue"], await copy.GetDialogItemsAsync(detail, inputs));
        string unfiltered = await copy.PreviewHtmlWithInputsAsync(inputs);
        Assert.Contains("ParcelAlpha", unfiltered);
        Assert.Contains("ParcelBeta", unfiltered);
        Assert.Contains("ParcelDelta", unfiltered);
        inputs[detail.InputPath()!] = "BayRed";
        string html = await copy.PreviewHtmlWithInputsAsync(inputs);
        Assert.Null(copy.ErrorMessage);
        Assert.DoesNotContain("ParcelAlpha", html);
        Assert.Contains("ParcelBeta", html);
        Assert.DoesNotContain("ParcelGamma", html);
        Assert.DoesNotContain("ParcelDelta", html);
        Assert.DoesNotContain("ParcelEpsilon", html);
        Assert.DoesNotContain("ParcelOrphan", html);
        inputs.Remove(master.InputPath()!);
        Assert.Empty(await copy.PreviewHtmlWithInputsAsync(inputs));
        Assert.Contains(master.Name, copy.ErrorMessage);
    }

    /// <summary>数据源、关系和控件改动会同步解绑，撤销恢复原键和从框，控件方向不能反转成环。</summary>
    /// <param name="operation">引起失效的设计动作。</param>
    /// <returns>撤销并核对关联元数据的任务。</returns>
    [Theory]
    [InlineData("relation")]
    [InlineData("disable")]
    [InlineData("remove")]
    [InlineData("source")]
    [InlineData("column")]
    public async Task StructuralEditClearsOnlyInvalidCascadeAndUndoRestoresIt(string operation)
    {
        var state = CreateWarehouseReport();
        var (master, detail) = Inputs(state);
        Assert.Same(detail, Assert.Single(state.DialogDetails(master)));
        Assert.Empty(state.DialogDetails(detail));
        state.EditDialogProperty(detail, "DetailControl", master.Name);
        Assert.Null(detail.Get("DetailControl"));
        var relation = Assert.Single(state.Report.DataRelations);
        switch (operation)
        {
            case "relation": state.RemoveDataRelation(relation); break;
            case "disable": state.UpdateDataRelation(relation, item => item.Enabled = false); break;
            case "remove": state.ChangeDialogOrder(detail, null); break;
            case "source": state.RemoveDataSource(state.Report.DataSources.Last()); break;
            case "column": state.EditDialogProperty(detail, "DataColumn", "Warehouses.Area"); break;
        }
        Assert.Null(master.Get("DetailControl"));
        await state.UndoAsync();
        (master, detail) = Inputs(state);
        Assert.Equal(detail.Name, master.Get("DetailControl"));
        Assert.Same(detail, Assert.Single(state.DialogDetails(master)));
    }

    /// <summary>从空白页新建对象表、关系、主带及从带，再用对话框面板命令建立级联绑定。</summary>
    /// <returns>仅包含字段结构和控件定义、未加载实际业务数据的设计状态。</returns>
    private static DesignerState CreateWarehouseReport()
    {
        DesignerState state = new();
        state.NewBlankReport();
        Assert.Empty(state.Report.DataSources);
        Assert.Empty(state.Report.Dialogs);
        Assert.Empty(state.Report.Pages.Single().Bands.SelectMany(band => band.Components));
        var warehouses = AddSource(state, "Warehouses", "Id", "Area");
        var shelves = AddSource(state, "Shelves", "Warehouse", "Slot", "Label");
        state.AddDataRelation();
        state.UpdateDataRelation(Assert.Single(state.Report.DataRelations), relation =>
        {
            relation.ParentDataSourceName = warehouses.Name;
            relation.ChildDataSourceName = shelves.Name;
            relation.ParentColumns = "Id";
            relation.ChildColumns = "Warehouse";
        });
        var parent = state.Report.Pages.Single().Bands.Single(band => band.Kind == ReportBandKind.Data);
        state.SelectBand(parent);
        state.ChangeSelectedDataBandSource(warehouses.Name);
        state.AddDataFieldText(warehouses, warehouses.Fields[1]);
        state.SelectBand(parent);
        var child = state.AddDetailBand(Assert.Single(state.DetailRelations(parent)));
        Assert.NotNull(child);
        Assert.Equal(parent.Name, child.ParentBandName);
        Assert.Equal(shelves.Name, child.DataSourceName);
        state.AddDataFieldText(shelves, shelves.Fields[2]);

        var page = state.AddDialog();
        var master = state.AddDialogControl(page, "ComboBoxControl");
        var detail = state.AddDialogControl(page, "ComboBoxControl");
        Assert.NotNull(master);
        Assert.NotNull(detail);
        state.EditDialogProperty(master, "DataColumn", "Warehouses.Area");
        state.EditDialogProperty(detail, "DataColumn", "Shelves.Slot");
        state.EditDialogProperty(master, "DetailControl", detail.Name);
        return state;
    }

    /// <summary>通过数据字典逐项设置表名、对象源和字段名，不嵌入预览用的记录。</summary>
    /// <param name="state">当前空白设计的状态。</param>
    /// <param name="name">业务注册使用的数据源内部名。</param>
    /// <param name="fields">按界面添加顺序给出的字段名。</param>
    /// <returns>新建并配置好的对象源。</returns>
    private static ReportDataSource AddSource(DesignerState state, string name, params string[] fields)
    {
        state.AddDataSource();
        var source = state.Report.DataSources.Last();
        state.UpdateDataSourceName(source, name);
        state.UpdateDataSourceKind(source, ReportDataSourceKind.Object);
        foreach (string field in fields)
        {
            state.AddDataField(source);
            state.UpdateDataFieldName(source, source.Fields.Last(), field);
        }
        return source;
    }

    /// <summary>撤销或重开后按当前对象树提取两个控件，避免误用旧实例导致候选测试失真。</summary>
    /// <param name="state">当前文档状态。</param>
    /// <returns>按创建顺序排列的主下拉和从下拉。</returns>
    private static (ReportDialogElement Master, ReportDialogElement Detail) Inputs(DesignerState state)
    {
        var inputs = Assert.Single(state.Report.Dialogs).Controls.Where(control => control.Kind == "ComboBoxControl").ToArray();
        Assert.Equal(2, inputs.Length);
        return (inputs[0], inputs[1]);
    }

    /// <summary>同一父级下重复显示值保留两条实际业务记录，排除其他父级的同名从项及孤立记录。</summary>
    /// <param name="html">当前输入对应的设计器预览或准备完成的业务报表。</param>
    private static void AssertHarborRed(string html)
    {
        Assert.Contains("ParcelAlpha", html);
        Assert.Contains("ParcelGamma", html);
        Assert.DoesNotContain("ParcelBeta", html);
        Assert.DoesNotContain("ParcelDelta", html);
        Assert.DoesNotContain("ParcelEpsilon", html);
        Assert.DoesNotContain("ParcelOrphan", html);
    }
}

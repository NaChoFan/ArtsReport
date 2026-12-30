using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Tests.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Designer;

/// <summary>从空白主从报表配置逐行开关、日期和联动条件，核对打印与交互预览使用同一批明细。</summary>
public sealed class DesignerDetailToggleTests
{
    private const string Sales = """
        [{"Id":1,"Client":"River","Day":"2026-01-01"},{"Id":2,"Client":"Sea","Day":"2026-01-07"},
         {"Id":3,"Client":"Lake","Day":"2026-01-09"},{"Id":4,"Client":"Forest","Day":"2026-01-10"}]
        """;
    private const string Lines = """
        [{"Fk":1,"Item":"Rock"},{"Fk":2,"Item":"RedBerry"},{"Fk":2,"Item":"GreenBerry"},{"Fk":3,"Item":"BlueBerry"}]
        """;
    private const string Preview = """{"version":1,"dataSources":{"Sales":""" + Sales + ",\"Lines\":" + Lines + "}}";
    private readonly LayoutPrintRecorder _printer = new();

    /// <summary>按当前业务主键展开与折叠，旧命令失效，选择不会写入模板。严格业务入口传入同一组选项后也能准备并离线打印。</summary>
    /// <param name="extension">测试往返的模板后缀。</param>
    /// <returns>完整的设计、预览、重开及模拟打印任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("xml")]
    [InlineData("json")]
    public async Task ToggleAndPrintOnlySelectedRows(string extension)
    {
        var state = CreateReport();
        var check = Assert.IsType<CheckBoxObject>(state.SelectedComponent);
        string name = "search." + extension;
        string content = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(content, name, Preview);
        Assert.Null(copy.ErrorMessage);
        Assert.Empty(copy.ImportDiagnostics);
        var controls = Assert.Single(copy.Report.Dialogs).Controls;
        var inputs = new Dictionary<string, string>
        {
            [controls[0].InputPath()!] = "2026-01-01",
            [controls[1].InputPath()!] = "2026-01-10",
            [controls[2].InputPath()!] = "false",
            [controls[3].InputPath()!] = "Lake",
        };
        string start = await copy.PreviewHtmlWithInputsAsync(inputs);
        Assert.Null(copy.ErrorMessage);
        Assert.DoesNotContain("River", start);
        Assert.DoesNotContain("Forest", start);
        Assert.Contains("Sea", start);
        Assert.Contains("Lake", start);
        Assert.DoesNotContain("Berry", start);
        var commands = Commands(start);
        Assert.Equal(2, commands.Length);
        await copy.ToggleDetailAsync(commands[0]);
        Assert.Null(copy.ErrorMessage);
        string open = Assert.IsType<string>(copy.PreviewHtml);
        AssertOpen(open);
        await copy.ToggleDetailAsync(commands[0]);
        Assert.Equal(open, copy.PreviewHtml);
        Assert.StartsWith("data:application/pdf;base64,", await copy.ExportPdfDataUrlAsync());
        Assert.False(copy.HasUnsavedChanges);
        string saved = await copy.SaveTemplateAsync(name);
        Assert.DoesNotContain("ExpandedKeys", saved);
        Assert.DoesNotContain("GreenBerry", saved);
        Assert.DoesNotContain(commands[0], saved);
        await copy.ToggleDetailAsync(Commands(open)[0]);
        Assert.DoesNotContain("Berry", copy.PreviewHtml);
        inputs[controls[2].InputPath()!] = "true";
        string filtered = await copy.PreviewHtmlWithInputsAsync(inputs);
        Assert.DoesNotContain("Sea", filtered);
        await copy.ToggleDetailAsync(Assert.Single(Commands(filtered)));
        Assert.Contains("BlueBerry", copy.PreviewHtml);
        Assert.DoesNotContain("RedBerry", copy.PreviewHtml);
        copy.EndInteractivePreview();
        Assert.Null(copy.PreviewHtml);

        using var report = new Report(printing: _printer);
        await report.LoadContentAsync(saved, name);
        report.RegisterJsonData("Sales", Sales);
        report.RegisterJsonData("Lines", Lines);
        inputs[controls[2].InputPath()!] = "false";
        foreach (var (key, value) in inputs) report.SetParameter(key, value);
        report.SetParameter(check.Name + ".ExpandedKeys", new[] { "2" });
        await report.PrepareAsync();
        string prepared = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        AssertOpen(prepared);
        Assert.Empty(Commands(prepared));
        Assert.True((await report.PrintPreparedAsync(new() { PrinterName = "离线" })).Success);
        AssertOpen(_printer.Text);
    }

    /// <summary>拒绝伪造的键字段与目标带，允许撤销整个绑定操作。</summary>
    /// <returns>验证撤销与重做的异步任务。</returns>
    [Fact]
    public async Task BindingIsValidatedAndUndoable()
    {
        var state = CreateReport();
        var toggle = Assert.IsType<CheckBoxObject>(state.SelectedComponent);
        string? detail = toggle.DetailBandName;
        Assert.NotNull(detail);
        state.SetDetailToggle(toggle, "Missing", "Id");
        state.SetDetailToggle(toggle, detail, "Missing");
        Assert.Equal(detail, toggle.DetailBandName);
        Assert.Equal("Id", toggle.DetailKeyField);
        await state.UndoAsync();
        Assert.Null(Assert.IsType<CheckBoxObject>(state.SelectedComponent).DetailBandName);
        await state.RedoAsync();
        Assert.Equal(detail, Assert.IsType<CheckBoxObject>(state.SelectedComponent).DetailBandName);
    }

    /// <summary>读取生成的预览命令，不以主键代替短期令牌。</summary>
    /// <param name="html">本轮渲染得到的页面。</param>
    /// <returns>按主行顺序排列的命令。</returns>
    private static string[] Commands(string html) =>
        Regex.Matches(html, "data-arts-toggle-detail=\"([a-f0-9]{32})\"").Select(match => match.Groups[1].Value).ToArray();

    /// <summary>核对过滤窗口内的两行，仅有一行的两条明细可见。</summary>
    /// <param name="html">准备好的预览或打印内容。</param>
    private static void AssertOpen(string html)
    {
        Assert.Contains("Sea", html);
        Assert.Contains("Lake", html);
        Assert.Contains("RedBerry", html);
        Assert.Contains("GreenBerry", html);
        Assert.DoesNotContain("BlueBerry", html);
        Assert.DoesNotContain("Forest", html);
        Assert.DoesNotContain("River", html);
    }

    /// <summary>新建两张对象表、主从关系、日期与可选客户条件，在主数据带放置切换复选框。</summary>
    /// <returns>只含设计结构且已选中复选框的状态。</returns>
    private static DesignerState CreateReport()
    {
        DesignerState state = new();
        state.NewBlankReport();
        var sales = AddSource(state, "Sales", "Id", "Client", "Day");
        var lines = AddSource(state, "Lines", "Fk", "Item");
        state.AddDataRelation();
        state.UpdateDataRelation(Assert.Single(state.Report.DataRelations), relation =>
        {
            relation.ParentDataSourceName = sales.Name;
            relation.ChildDataSourceName = lines.Name;
            relation.ParentColumns = "Id";
            relation.ChildColumns = "Fk";
        });
        var parent = state.Report.Pages.Single().Bands.Single(band => band.Kind == ReportBandKind.Data);
        state.SelectBand(parent);
        state.ChangeSelectedDataBandSource(sales.Name);
        state.AddDataFieldText(sales, sales.Fields[1]);
        state.SelectBand(parent);
        var detail = state.AddDetailBand(Assert.Single(state.DetailRelations(parent)));
        Assert.NotNull(detail);
        state.AddDataFieldText(lines, lines.Fields[1]);
        var page = state.AddDialog();
        var start = state.AddDialogControl(page, "DateTimePickerControl")!;
        var end = state.AddDialogControl(page, "DateTimePickerControl")!;
        var enable = state.AddDialogControl(page, "CheckBoxControl")!;
        var list = state.AddDialogControl(page, "CheckedListBoxControl")!;
        state.EditDialogProperty(list, "DataColumn", "Sales.Client");
        state.EditDialogProperty(list, "ArtsReport.EnableWhen", enable.InputPath()!);
        parent.FilterExpression = $"[Sales.Day] > {start.Name}.Value && [Sales.Day] < {end.Name}.Value";
        state.SelectBand(parent);
        state.AddCheckBox();
        state.SetDetailToggle(Assert.IsType<CheckBoxObject>(state.SelectedComponent), detail.Name, "Id");
        return state;
    }

    /// <summary>逐项定义对象表与字段，模板本身不含授权数据。</summary>
    /// <param name="state">当前设计器。</param>
    /// <param name="name">业务表名。</param>
    /// <param name="fields">按界面顺序添加的字段。</param>
    /// <returns>新建的表。</returns>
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
}

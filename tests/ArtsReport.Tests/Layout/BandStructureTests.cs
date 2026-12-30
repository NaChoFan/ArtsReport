using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Layout;

/// <summary>从空白设计、原生 FRX 与实际记录三个入口核对补行和同表层级，检查跨页坐标、异常输入和往返。</summary>
public sealed class BandStructureTests
{
    private const string Native = """
        <Report><Dictionary><TableDataSource Name="Nodes" Enabled="true">
          <Column Name="Key" DataType="System.Int32"/><Column Name="Parent" DataType="System.Int32"/>
          <Column Name="Label" DataType="System.String"/>
        </TableDataSource></Dictionary>
        <ReportPage Name="Page"><DataBand Name="Items" Height="37.8" DataSource="Nodes"
             IdColumn="Nodes.Key" ParentIdColumn="Nodes.Parent" Indent="18.9">
          <TextObject Name="Title" Width="150" Height="25" Text="[Nodes.Label]"/>
          <ChildBand Name="Padding" Height="37.8" CompleteToNRows="7">
            <TextObject Name="Line" Width="150" Height="25" Text="Pad=[Row#]"/>
          </ChildBand>
        </DataBand></ReportPage></Report>
        """;

    /// <summary>父记录可以晚于子记录，层级顺序不随换页丢失。被筛去的父行不应导致剩余分支消失。</summary>
    /// <returns>严格原生模板读取和分页验证。</returns>
    [Fact]
    public async Task NativeHierarchyAndPaddingSurvivePageBreaks()
    {
        var report = await ReadAsync(Native);
        var page = Assert.Single(report.Pages);
        page.Settings.Height = 34;
        page.Settings.TopMargin = page.Settings.BottomMargin = 5;
        var data = page.Bands.Single(item => item.Kind == ReportBandKind.Data);
        Assert.Equal("Nodes.Key", data.IdColumn);
        Assert.Equal("Nodes.Parent", data.ParentIdColumn);
        Assert.Equal(5d, data.Indent, 6);
        Assert.Equal(7, page.Bands.Single(item => item.Kind == ReportBandKind.Child).CompleteToNRows);
        var rows = new[] { Row(4, 3, "Leaf"), Row(3, 1, "Branch"), Row(2, 1, "Other"), Row(1, null, "Root"), Row(5, 77, "Orphan") };
        var layout = await LayoutAsync(report, rows);
        Assert.True(layout.Pages.Count > 1);
        var items = layout.Pages.SelectMany(item => item.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(new[] { "Root", "Branch", "Leaf", "Other", "Orphan", "Pad=6", "Pad=7" },
            items.Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text));
        Assert.Equal(new[] { 0d, 5d, 10d, 5d, 0d, 0d, 0d }, items.Select(item => Math.Round(item.Bounds.Left - items[0].Bounds.Left, 4)));
        Assert.Equal(0, data.Components.Single().Left);
        Assert.Equal("Leaf", rows[0].Get("Label"));
        data.MaxRows = 2;
        var limited = await LayoutAsync(report, rows);
        var texts = Texts(limited);
        Assert.Equal(new[] { "Root", "Branch", "Pad=3", "Pad=4", "Pad=5", "Pad=6", "Pad=7" }, texts);
    }

    /// <summary>空表补满目标行，已达到或超过目标则不额外插入子带；真实记录不能因补行目标而被截断。</summary>
    /// <param name="count">真实记录数。</param>
    /// <param name="padded">预期补出的行数。</param>
    /// <returns>不同行数下的布局任务。</returns>
    [Theory]
    [InlineData(0, 7)]
    [InlineData(6, 1)]
    [InlineData(7, 0)]
    [InlineData(9, 0)]
    public async Task PaddingIsOnlyTheShortfall(int count, int padded)
    {
        var report = await ReadAsync(Native);
        var rows = Enumerable.Range(1, count).Select(index => Row(index, null, "Data" + index)).ToArray();
        var texts = Texts(await LayoutAsync(report, rows));
        Assert.Equal(count + padded, texts.Length);
        Assert.Equal(Enumerable.Range(count + 1, padded).Select(number => "Pad=" + number), texts.Skip(count));
    }

    /// <summary>重复键、空键、闭环、超出页宽和数值溢出必须显式终止，不能漏行或悄悄裁掉层级内容。</summary>
    /// <param name="problem">本次构造的不合法输入。</param>
    /// <param name="message">应保留的错误原因。</param>
    /// <returns>布局诊断任务。</returns>
    [Theory]
    [InlineData("duplicate", "重复")]
    [InlineData("missing", "缺失")]
    [InlineData("cycle", "循环")]
    [InlineData("self", "循环")]
    [InlineData("width", "栏宽")]
    [InlineData("overflow", "溢出")]
    public async Task RejectsInvalidHierarchy(string problem, string message)
    {
        var report = await ReadAsync(Native);
        var band = report.Pages.Single().Bands.Single(item => item.Kind == ReportBandKind.Data);
        var rows = new[] { Row(1, null, "Root"), Row(2, 1, "Branch"), Row(3, 2, "Leaf") };
        switch (problem)
        {
            case "duplicate": rows[2].Set("Key", 1); break;
            case "missing": rows[2].Set("Key", null); break;
            case "cycle": rows[1].Set("Parent", 3); break;
            case "self": rows[1].Set("Parent", 2); break;
            case "width": band.Indent = 500; break;
            case "overflow": band.Indent = double.MaxValue; break;
        }
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => LayoutAsync(report, rows));
        Assert.Contains(message, error.Message);
    }

    /// <summary>错误的补行配置不应降级为每行重复子带，错误的缩进及单边层级引用也须在导入时拒绝。</summary>
    /// <param name="before">原生属性。</param>
    /// <param name="after">非法值或残缺结构。</param>
    /// <returns>严格导入诊断任务。</returns>
    [Theory]
    [InlineData("CompleteToNRows=\"7\"", "CompleteToNRows=\"2147483648\"")]
    [InlineData("CompleteToNRows=\"7\"", "CompleteToNRows=\"-1\"")]
    [InlineData("Indent=\"18.9\"", "Indent=\"Infinity\"")]
    [InlineData("ParentIdColumn=\"Nodes.Parent\"", "")]
    public async Task RejectsInvalidNativeAttributes(string before, string after)
    {
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => ReadAsync(Native.Replace(before, after)));
    }

    /// <summary>通过真实设计命令从空白表建立自引用层级和子带补行，检查字段改名、撤销及三格式保存重开。</summary>
    /// <param name="extension">设计文件后缀。</param>
    /// <returns>设计、重开、HTML 预览和 PDF 导出的任务。</returns>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task BuildFromBlankAndReopen(string extension)
    {
        DesignerState state = new();
        state.NewBlankReport();
        state.AddDataSource();
        var source = Assert.Single(state.Report.DataSources);
        state.UpdateDataSourceName(source, "Nodes");
        state.UpdateDataSourceKind(source, ReportDataSourceKind.Object);
        foreach (var column in new[] { "Key", "Parent", "Label" })
        {
            state.AddDataField(source);
            state.UpdateDataFieldName(source, source.Fields.Last(), column);
        }
        var parent = state.Report.Pages.Single().Bands.Single(band => band.Kind == ReportBandKind.Data);
        state.SelectBand(parent);
        state.ChangeSelectedDataBandSource(source.Name);
        state.SetBandHierarchy(parent, "Key", "Key", 8);
        Assert.Null(parent.IdColumn);
        state.SetBandHierarchy(parent, "Key", "Parent", 8);
        Assert.Equal("Nodes.Key", parent.IdColumn);
        state.UpdateDataFieldName(source, source.Fields[1], "Up");
        Assert.Equal("Nodes.Up", parent.ParentIdColumn);
        state.AddDataFieldText(source, source.Fields[2]);
        var child = state.AddBand(ReportBandKind.Child)!;
        child.ParentBandName = parent.Name;
        state.SetBandCompletion(child, 4);
        Assert.Equal(4, child.CompleteToNRows);
        await state.UndoAsync();
        Assert.Equal(0, state.SelectedBand!.CompleteToNRows);
        await state.RedoAsync();
        Assert.Equal(4, state.SelectedBand!.CompleteToNRows);
        state.AddText();
        Assert.IsType<TextObject>(state.SelectedComponent).Text = "Blank=[Row#]";
        string name = "branches." + extension;
        string saved = await state.SaveTemplateAsync(name);
        Assert.Null(state.ErrorMessage);
        var copy = new DesignerState();
        await copy.OpenTemplateWithPreviewDataAsync(saved, name,
            """{"version":1,"dataSources":{"Nodes":[{"Key":2,"Up":1,"Label":"ChildValue"},{"Key":1,"Label":"RootValue"}]}}""");
        Assert.Null(copy.ErrorMessage);
        Assert.Empty(copy.ImportDiagnostics);
        string html = await copy.PreviewHtmlAsync();
        Assert.Null(copy.ErrorMessage);
        Assert.Contains("RootValue", html);
        Assert.True(html.IndexOf("RootValue", StringComparison.Ordinal) < html.IndexOf("ChildValue", StringComparison.Ordinal));
        Assert.Contains("Blank=3", html);
        Assert.Contains("Blank=4", html);
        Assert.DoesNotContain("Blank=1", html);
        Assert.StartsWith("data:application/pdf;base64,", await copy.ExportPdfDataUrlAsync());
    }

    /// <summary>显式创建仅由原始行组成的节点，根节点可缺少父键属性。</summary>
    /// <param name="id">当前节点的唯一键。</param>
    /// <param name="parent">指向另一个节点的可选标识。</param>
    /// <param name="label">布局中用来核对顺序的文本。</param>
    /// <returns>当前记录。</returns>
    private static ReportDataRow Row(int id, int? parent, string label)
    {
        var row = new ReportDataRow();
        row.Set("Key", id);
        row.Set("Label", label);
        if (parent.HasValue) row.Set("Parent", parent.Value);
        return row;
    }

    /// <summary>使用正式的基础表达式求值器，以便同时检查字段值和子带行号。</summary>
    /// <param name="report">承载层级和补行定义的模板。</param>
    /// <param name="rows">按源顺序提供的行。</param>
    /// <returns>实际分页结果。</returns>
    private static Task<ReportLayoutDocument> LayoutAsync(ReportDocument report, ReportDataRow[] rows)
    {
        var context = new ReportExecutionContext();
        context.SetTable(new ReportDataTable("Nodes", rows));
        BasicReportExpressionEvaluator evaluator = new();
        return new ReportLayoutEngine().LayoutAsync(report, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, execution) => evaluator.Evaluate(expression, new() { ExecutionContext = execution }),
        });
    }

    /// <summary>按页面和带的物理顺序获取测试报表输出。</summary>
    /// <param name="layout">已完成分页的文档。</param>
    /// <returns>全部文本行。</returns>
    private static string[] Texts(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text).ToArray();

    /// <summary>按严格模式读取测试生成的原生 FRX。</summary>
    /// <param name="xml">内存模板。</param>
    /// <returns>已解析的通用报表。</returns>
    private static async Task<ReportDocument> ReadAsync(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}

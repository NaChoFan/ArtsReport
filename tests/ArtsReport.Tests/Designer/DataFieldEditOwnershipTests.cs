using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>失效字典回调不得改外部对象或写当前报告历史，有效编辑仍保持原撤销和预览链。</summary>
public sealed class DataFieldEditOwnershipTests
{
    /// <summary>外部数据源/字段的增删改都被忽略，更新委托不执行，保存点与历史不变。</summary>
    [Theory]
    [InlineData("add")][InlineData("update")][InlineData("remove")]
    public async Task ForeignDefinitionsCannotWriteCurrentHistory(string operation)
    {
        DesignerState state = new(); ReportDataField field = new() { Name = "Amount" };
        ReportDataSource source = new() { Name = "Foreign", Fields = [field] };
        string before = await state.CaptureSavePointAsync(); bool undo = state.CanUndo, dirty = state.HasUnsavedChanges; bool called = false;
        if (operation == "add") state.AddDataField(source);
        if (operation == "update") state.UpdateDataField(field, item => { called = true; item.Path = "Changed"; });
        if (operation == "remove") state.RemoveDataField(source, field);
        Assert.False(called); Assert.Null(field.Path); Assert.Same(field, Assert.Single(source.Fields));
        Assert.Equal(before, await state.CaptureSavePointAsync()); Assert.Equal(undo, state.CanUndo); Assert.Equal(dirty, state.HasUnsavedChanges);
    }

    /// <summary>字段虽在报告内但不属于传入源时，删除也不能生成无效撤销。</summary>
    [Fact]
    public async Task WrongSourcePairCannotRemoveCurrentField()
    {
        var (state, source, field) = Create(); ReportDataSource other = new() { Name = "Other" }; state.Report.DataSources.Add(other);
        string before = await state.CaptureSavePointAsync(); state.RemoveDataField(other, field);
        Assert.Same(field, Assert.Single(source.Fields)); Assert.False(state.CanUndo); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>撤销会重建实际对象树，同名的旧实例也不能继续提交。</summary>
    [Fact]
    public async Task UndoInvalidatesOldFieldIdentity()
    {
        var (state, source, field) = Create(); state.UpdateDataField(field, item => item.Path = "Mapped"); await state.UndoAsync();
        string before = await state.CaptureSavePointAsync(); bool called = false;
        state.UpdateDataField(field, item => { called = true; item.Path = "Late"; }); state.AddDataField(source); state.RemoveDataField(source, field);
        Assert.False(called); Assert.Equal("Mapped", field.Path); Assert.Same(field, Assert.Single(source.Fields));
        Assert.False(state.CanUndo); Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>有效但禁用的字典仍可维护，防护不是运行启用策略；每个操作仍只一次撤销。</summary>
    [Fact]
    public async Task DisabledCurrentDefinitionsRemainEditable()
    {
        var (state, source, field) = Create(); source.Enabled = false; field.Enabled = false;
        state.UpdateDataField(field, item => item.Path = "金额(元)"); Assert.Equal("金额(元)", field.Path);
        await state.UndoAsync(); Assert.False(state.CanUndo); Assert.Null(state.Report.DataSources[0].Fields[0].Path);
        var current = state.Report.DataSources[0]; state.AddDataField(current); Assert.Equal(2, current.Fields.Count);
        await state.UndoAsync(); Assert.False(state.CanUndo);
        current = state.Report.DataSources[0]; state.RemoveDataField(current, current.Fields[0]); Assert.Empty(current.Fields);
        await state.UndoAsync(); Assert.False(state.CanUndo); Assert.Single(state.Report.DataSources[0].Fields);
    }

    /// <summary>有效Path编辑仍可走候选、显式JSON试算及完整HTML；外部字段编辑不干扰已供预览数据。</summary>
    [Fact]
    public async Task CurrentMappingStillReachesPreview()
    {
        var (state, source, field) = Create(); var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportBand band = new() { Kind = ReportBandKind.Data, Height = 25 }; page.Bands.Add(band); state.SelectBand(band);
        state.UpdateDataField(field, item => item.Path = "金额(元)"); state.AddDataFieldText(source, field);
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", text.Expression!, "{\"金额(元)\":3}");
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal("3", sample.DisplayValue);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"金额(元)":3}]}}"""));
        string before = await state.CaptureSavePointAsync(); state.UpdateDataField(new() { Name = "Amount" }, item => item.Path = "Late");
        Assert.Equal(before, await state.CaptureSavePointAsync());
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal("3", System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value));
    }

    /// <summary>空输入仍是调用错误，不借失效回调保护改变原异常契约。</summary>
    [Fact]
    public void NullArgumentsStillThrow()
    {
        DesignerState state = new(); Assert.Throws<ArgumentNullException>(() => state.AddDataField(null!));
        Assert.Throws<ArgumentNullException>(() => state.UpdateDataField(null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => state.UpdateDataField(new(), null!));
        Assert.Throws<ArgumentNullException>(() => state.RemoveDataField(null!, new()));
        Assert.Throws<ArgumentNullException>(() => state.RemoveDataField(new(), null!));
    }

    private static (DesignerState State, ReportDataSource Source, ReportDataField Field) Create()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); ReportDataField field = new() { Name = "Amount", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不执行", Fields = [field] };
        state.Report.DataSources.Add(source); return (state, source, field);
    }
}

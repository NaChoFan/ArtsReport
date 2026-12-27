using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>字段改名只维护代码引用，不能修改作者的提示字符串或注释；仍委托原单次撤销链。</summary>
public sealed class FieldRenameCodeProtectionTests
{
    /// <summary>沿产品共享扫描保护字符串/注释，插值孔仍是代码；这些用例只验证改写而不执行脚本。</summary>
    [Theory]
    [InlineData("'[Fields.Amount]' + [Fields.Amount]", "'[Fields.Amount]' + [Fields.Total]")]
    [InlineData("\"[Fields.Amount]\" + [Fields.Amount]", "\"[Fields.Amount]\" + [Fields.Total]")]
    [InlineData("/* [Fields.Amount] */ [Fields.Amount]", "/* [Fields.Amount] */ [Fields.Total]")]
    [InlineData("[Fields.Amount] // [Fields.Amount]", "[Fields.Total] // [Fields.Amount]")]
    [InlineData("@\"[Fields.Amount]\" + [Fields.Amount]", "@\"[Fields.Amount]\" + [Fields.Total]")]
    [InlineData("$\"示例[Fields.Amount] {[Fields.Amount]}\"", "$\"示例[Fields.Amount] {[Fields.Total]}\"")]
    [InlineData("\"\"\"[Fields.Amount]\"\"\" + [Fields.Amount]", "\"\"\"[Fields.Amount]\"\"\" + [Fields.Total]")]
    public void RenamePreservesNonCode(string original, string expected)
    {
        var (state, source, field, band) = CreateState(); TextObject text = new() { Name = "Target", Expression = original };
        band.Components.Add(text); state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal(expected, text.Expression);
    }

    /// <summary>替换值必须作为字面量插入，不能将新名字里的$&amp;等符号解释成正则替换指令。</summary>
    [Fact]
    public void NewNameIsNotARegexReplacementProgram()
    {
        var (state, source, field, band) = CreateState(); TextObject text = new() { Expression = "[Fields.Amount]" };
        band.Components.Add(text); state.UpdateDataFieldName(source, field, "$&Total");
        Assert.Equal("$&Total", field.Name); Assert.Equal("[Fields.$&Total]", text.Expression);
    }

    /// <summary>所有已接统一入口的属性同样保护代码区，前缀/参数/外源不变，并保持一次撤销重做。</summary>
    [Fact]
    public async Task SharedCallersAndUndoPreserveLiterals()
    {
        var (state, source, field, band) = CreateState();
        const string original = "'[Fields.Amount]' + [Fields.Amount] + [Fields.AmountExtra] + [Parameters.Amount]";
        const string expected = "'[Fields.Amount]' + [Fields.Total] + [Fields.AmountExtra] + [Parameters.Amount]";
        source.Fields.Add(new() { Name = "Computed", Expression = original });
        source.Parameters.Add(new() { Name = "Input", Expression = original });
        band.FilterExpression = original;
        TextObject text = new() { Name = "Target", Expression = original, ConditionalFormats = [new() { Condition = original }] };
        TableObject table = new() { Rows = [new() { Cells = [new() { Expression = original, ConditionalFormats = [new() { Condition = original }] }] }] };
        ChartObject chart = new() { DataSourceName = "Rows", ValueExpression = original };
        MatrixObject matrix = new() { DataSourceName = "Rows", ValueExpression = original };
        band.Components.AddRange([text, table, chart, matrix]);
        ReportBand foreign = new() { Name = "OtherBand", DataSourceName = "Other", Components = [new TextObject { Expression = original }] };
        state.Report.Pages[0].Bands.Add(foreign);
        state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal(expected, source.Fields[1].Expression); Assert.Equal(expected, source.Parameters[0].Expression);
        Assert.Equal(expected, band.FilterExpression); Assert.Equal(expected, text.Expression); Assert.Equal(expected, text.ConditionalFormats[0].Condition);
        Assert.Equal(expected, table.Rows[0].Cells[0].Expression); Assert.Equal(expected, table.Rows[0].Cells[0].ConditionalFormats[0].Condition);
        Assert.Equal(expected, chart.ValueExpression); Assert.Equal(expected, matrix.ValueExpression);
        Assert.Equal(original, Assert.IsType<TextObject>(foreign.Components[0]).Expression);
        await state.UndoAsync(); Assert.False(state.CanUndo);
        Assert.Equal("Amount", state.Report.DataSources[0].Fields[0].Name);
        Assert.Equal(original, FindText(state).Expression);
        await state.RedoAsync(); Assert.Equal("Total", state.Report.DataSources[0].Fields[0].Name); Assert.Equal(expected, FindText(state).Expression);
    }

    /// <summary>原物理Path不因内部名改动而变化，显式JSON试算和完整HTML都保留提示字面量并读到真实数值。</summary>
    [Fact]
    public async Task RenameMappedFieldPreservesLiteralThroughPreview()
    {
        var (state, source, field, band) = CreateState(); field.Path = "金额(元)";
        state.SelectBand(band); state.AddDataFieldText(source, field);
        var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.Expression = "[Fields.Amount] + 1";
        TextObject caption = new() { Name = "Caption", Expression = "\"[Fields.Amount]:\"", Top = 12, Height = 8, Width = 60 };
        band.Components.Add(caption);
        state.UpdateDataFieldName(source, field, "Total");
        Assert.Equal("金额(元)", field.Path);
        Assert.Equal("[Fields.Total] + 1", text.Expression);
        Assert.Equal("\"[Fields.Amount]:\"", caption.Expression);
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", text.Expression, "{\"金额(元)\":3}");
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal("4", sample.DisplayValue);
        var captionSample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", caption.Expression, "{}");
        Assert.True(captionSample.Succeeded, captionSample.Error); Assert.Equal("[Fields.Amount]:", captionSample.DisplayValue);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"金额(元)":3}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.NotEmpty(html); Assert.Null(state.ErrorMessage);
        var displayed = System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>")
            .Cast<System.Text.RegularExpressions.Match>().Select(match => System.Net.WebUtility.HtmlDecode(match.Groups["value"].Value)).ToArray();
        Assert.Equal(2, displayed.Length); Assert.Contains("[Fields.Amount]:", displayed); Assert.Contains("4", displayed);
    }

    private static TextObject FindText(DesignerState state) => state.Report.Pages[0].Bands.SelectMany(item => item.Components).OfType<TextObject>().Single(item => item.Name == "Target");

    private static (DesignerState State, ReportDataSource Source, ReportDataField Field, ReportBand Band) CreateState()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportDataField field = new() { Name = "Amount", DataType = "Decimal" };
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [field] };
        state.Report.DataSources.Add(source); ReportBand band = new() { Name = "Data", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 25 }; page.Bands.Add(band);
        return (state, source, field, band);
    }
}

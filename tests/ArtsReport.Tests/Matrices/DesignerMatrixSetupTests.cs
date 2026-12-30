using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArtsReport.Tests.Matrices;

/// <summary>从空白页经过真实设计器命令建立数据、分组和指标，验证保存重开后仍能使用同一矩阵布局。</summary>
public sealed class DesignerMatrixSetupTests
{
    /// <summary>单轴使用一个固定空白组，不重复汇总缺失的方向。双轴支持子级分组和两种指标排列。</summary>
    /// <param name="rows">是否按区域分行。</param>
    /// <param name="columns">是否按年度分列。</param>
    /// <param name="sideBySide">双指标是否横向显示，空值代表单指标。</param>
    /// <returns>完整撤销、重做、存取和 HTML 预览的异步任务。</returns>
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    public async Task BlankReportBuildsAndPreviewsMatrix(bool rows, bool columns, bool? sideBySide)
    {
        var (state, matrix, source) = CreateBlankMatrix();
        var draft = new DesignerMatrixSetup(source)
        {
            Row = rows ? "[Data1.Region]" : "",
            Column = columns ? "[Data1.Year]" : "",
            ChildRow = sideBySide.HasValue ? "[Data1.City]" : "",
            ChildColumn = sideBySide.HasValue ? "[Data1.Quarter]" : "",
            Value = "[Data1.Revenue]",
            HasSecondMeasure = sideBySide.HasValue,
            SideBySide = sideBySide == true,
        };

        Assert.True(draft.Apply(state, matrix));
        await state.UndoAsync();
        Assert.Empty(Assert.IsType<MatrixObject>(state.SelectedComponent).RowDimensions);
        await state.RedoAsync();
        var reopened = new DesignerState();
        await reopened.OpenJsonAsync(await state.SaveJsonAsync());
        Assert.Null(reopened.ErrorMessage);
        var result = Assert.Single(reopened.Report.Pages.Single().Bands.SelectMany(band => band.Components).OfType<MatrixObject>());
        Assert.Equal("Data1", result.DataSourceName);
        Assert.Equal(rows ? "[Data1.Region]" : "\" \"", result.RowExpression);
        Assert.Equal(columns ? "[Data1.Year]" : "\" \"", result.ColumnExpression);
        Assert.Equal(rows, result.ShowColumnTotals);
        Assert.Equal(columns, result.ShowRowTotals);
        Assert.Equal(sideBySide.HasValue, result.ShowSubtotals);
        Assert.Equal(sideBySide.HasValue, result.ShowColumnSubtotals);
        Assert.Equal(sideBySide.HasValue ? 2 : 0, result.RowMeasures.Count);
        Assert.Equal(sideBySide == true, result.MeasuresSideBySide);
        var html = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Null(reopened.ErrorMessage);
        Assert.Contains("29966", html);
        if (rows) Assert.Contains("WestRegion", html);
        if (columns) Assert.Contains("YearGroup", html);
        if (sideBySide.HasValue)
        {
            Assert.Contains("CityGroup", html);
            Assert.Contains("QuarterGroup", html);
            Assert.Contains("记录数", html);
            Assert.Contains("营业额", html);
        }
    }

    /// <summary>实际面板只列出可绑定字段，未选择方向、重复分层或提交旧来源都不能覆盖既有配置。</summary>
    /// <returns>对 Razor 静态输出和失效选择保护的检查任务。</returns>
    [Fact]
    public async Task FieldSelectorOmitsDisabledFieldsAndGuardsStaleChoices()
    {
        var (state, matrix, source) = CreateBlankMatrix();
        var draft = new DesignerMatrixSetup(source) { Aggregate = MatrixAggregateKind.Count };
        Assert.False(draft.Apply(state, matrix));
        draft.Row = draft.ChildRow = "[Data1.City]";
        Assert.False(draft.Apply(state, matrix));
        draft.ChildRow = "";
        Assert.True(draft.Apply(state, matrix));
        Assert.Null(matrix.ValueExpression);
        state.UpdateDataField(source.Fields.Single(field => field.Name == "City"), field => field.Enabled = false);
        Assert.False(draft.Apply(state, matrix));
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Matrix"] = matrix, ["State"] = state });
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            WebUtility.HtmlDecode((await renderer.RenderComponentAsync<MatrixFieldSetup>(parameters)).ToHtmlString()));
        Assert.Contains("不按行分组", html);
        Assert.Contains("不按列分组", html);
        Assert.Contains("添加第二指标", html);
        Assert.Contains("行标题图片字段", html);
        Assert.Contains("列标题图片字段", html);
        Assert.Contains("[Data1.Revenue]", html);
        Assert.DoesNotContain("[Data1.City]", html);
        await state.UndoAsync();
        Assert.False(draft.Apply(state, Assert.IsType<MatrixObject>(state.SelectedComponent)));
    }

    /// <summary>从空白矩阵绑定行列标题图片，确认实际图片进入预览并能独立删除，禁用字段或多层分组不允许新建图片。</summary>
    /// <returns>保存重开、生成 HTML 和撤销单次移除操作的异步任务。</returns>
    [Fact]
    public async Task SingleLevelHeadersLoadPicturesFromGroupFields()
    {
        const string png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        var (state, matrix, source) = CreateBlankMatrix();
        state.AddDataField(source);
        state.UpdateDataField(source.Fields[^1], field => field.Name = "Logo");
        state.UpdateDataSourceSource(source, $$"""
            [{"Region":"West","Year":"Year1","City":"City1","Logo":"{{png}}"},
             {"Region":"West","Year":"Year1","City":"City1","Logo":""}]
            """);
        var draft = new DesignerMatrixSetup(source)
        {
            Row = "[Data1.Region]", Column = "[Data1.Year]", Aggregate = MatrixAggregateKind.Count,
        };
        Assert.True(draft.Apply(state, matrix));
        Assert.False(draft.SetHeaderPicture(state, matrix, true, "[Data1.Missing]"));
        Assert.True(draft.SetHeaderPicture(state, matrix, true, "[Data1.Logo]"));
        Assert.True(draft.SetHeaderPicture(state, matrix, false, "[Data1.Logo]"));
        var reopened = new DesignerState();
        await reopened.OpenJsonAsync(await state.SaveJsonAsync());
        var result = Assert.Single(reopened.Report.Pages.Single().Bands.SelectMany(band => band.Components).OfType<MatrixObject>());
        foreach (bool row in new[] { true, false })
        {
            var cell = DesignerMatrixSetup.HeaderCell(result, row)!;
            var picture = Assert.IsType<PictureObject>(Assert.Single(cell.Components));
            Assert.Equal(PictureSourceKind.DataField, picture.SourceKind);
            Assert.Equal("Data1.Logo", picture.Source);
            Assert.True(cell.Padding!.Left >= picture.Left + picture.Width);
        }
        var html = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Null(reopened.ErrorMessage);
        Assert.Contains("data:image/png;base64,", html);
        Assert.True(draft.SetHeaderPicture(state, matrix, true, ""));
        Assert.Empty(DesignerMatrixSetup.HeaderCell(matrix, true)!.Components);
        Assert.Single(DesignerMatrixSetup.HeaderCell(matrix, false)!.Components);
        draft.ChildRow = "[Data1.City]";
        Assert.True(draft.Apply(state, matrix));
        Assert.False(draft.SetHeaderPicture(state, matrix, true, "[Data1.Logo]"));
        await state.UndoAsync();
        await state.UndoAsync();
        Assert.Single(DesignerMatrixSetup.HeaderCell(Assert.IsType<MatrixObject>(state.SelectedComponent), true)!.Components);
    }

    /// <summary>仅用设计器命令新建报表、JSON 数据源、字段和汇总带上的空矩阵，避免依赖示例或导入文件。</summary>
    /// <returns>新建的工作区、当前选中的矩阵与本次添加的源。</returns>
    private static (DesignerState State, MatrixObject Matrix, ReportDataSource Source) CreateBlankMatrix()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        Assert.Empty(state.Report.DataSources);
        state.AddDataSource();
        var source = Assert.Single(state.Report.DataSources);
        state.UpdateDataSourceSource(source, """
            [{"Region":"WestRegion","City":"CityGroup","Year":"YearGroup","Quarter":"QuarterGroup","Revenue":12345},
             {"Region":"WestRegion","City":"CityGroup","Year":"YearGroup","Quarter":"QuarterGroup","Revenue":17621}]
            """);
        foreach (var name in new[] { "Region", "City", "Year", "Quarter", "Revenue" })
        {
            state.AddDataField(source);
            state.UpdateDataField(source.Fields[^1], field =>
            {
                field.Name = name;
                field.DisplayName = name == "Revenue" ? "营业额" : name;
                field.DataType = name == "Revenue" ? "Decimal" : "String";
            });
        }
        Assert.NotNull(state.AddBand(ReportBandKind.ReportSummary));
        state.AddMatrix();
        return (state, Assert.IsType<MatrixObject>(state.SelectedComponent), source);
    }
}

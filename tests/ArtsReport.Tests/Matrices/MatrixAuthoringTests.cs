using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证普通矩阵的从零创作、跨格式往返、明细授权和受限事件识别。测试数据及原型均为独立构建。</summary>
public sealed class MatrixAuthoringTests
{
    /// <summary>明细按两个字段拼出的名称和另一字段筛选，设计器引用预检与正式布局采用相同的分段及参数语义。</summary>
    [Fact]
    public async Task DetailFilterConcatenatesOnlyExplicitStringOperands()
    {
        var (state, _) = Create();
        state.Report.Parameters.Add(new() { Name = "Pick", Parameters = [new() { Name = "Name", DefaultValue = "East + 1" }] });
        state.Report.Parameters.Add(new() { Name = "Key", DataType = "Int32", DefaultValue = "75" });
        var body = state.Report.Pages.Single().Bands.Single(band => band.Kind == ReportBandKind.Data);
        body.DataSourceName = "Data1";
        body.FilterExpression = """[Data1.Shop] + " + " + [Fields.Season] == [Parameters.Pick.Name] && [Data1.Units] == [Parameters.Key]""";
        body.Components.Add(new TextObject { Name = "Selected", Text = "ticket-[Data1.Units]", Width = 80, Height = 8 });
        var fields = ReportBandExpressionReferences.GetFilterFieldPaths(body.FilterExpression, body.DataSourceName);
        Assert.Equal(["Shop", "Season", "Parameters.Pick.Name", "Units", "Parameters.Key"], fields);
        Assert.Equal(["Route.First", "Route.Last", "Parameters.Name"],
            ReportBandExpressionReferences.GetFilterFieldPaths("""[Data1.Route.First] + " " + [Data1.Route.Last] == [Parameters.Name]""", "Data1"));
        var html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains("ticket-75", html);
        Assert.DoesNotContain("ticket-85", html);
        Assert.DoesNotContain("ticket-4", html);
    }

    /// <summary>报表正文的可见引号不会遮蔽参数，代码字面量中的同名占位符仍保留原文。</summary>
    [Fact]
    public async Task VisibleQuotesDoNotHideNestedDetailParameters()
    {
        const string source = """
            <Report><Dictionary><Parameter Name="Pick"><Parameter Name="Area" Value="West"/></Parameter></Dictionary>
              <ReportPage Name="Orders"><ReportTitleBand Name="Title" Height="60">
                <TextObject Name="City" Width="440" Height="22" Text="Region &quot;[Pick.Area]&quot;"/>
                <TextObject Name="Note" Top="23" Width="440" Height="22" Text="[&quot;[Pick.Area]&quot;]"/>
              </ReportTitleBand></ReportPage>
            </Report>
            """;
        var state = new DesignerState();
        await state.OpenTemplateAsync(source, "quoted.frx");
        Assert.Null(state.ErrorMessage);
        var html = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains("Region \"West\"", html);
        Assert.Contains("[Pick.Area]", html);
    }

    /// <summary>数字维度保留原值用于条件和排序，显示标签、门槛矩形及隔行色可保存并重新绘制。</summary>
    [Fact]
    public async Task BlankDesignPersistsLabelsMarksAndConditions()
    {
        var (state, matrix) = Create();
        matrix.ColumnDimensions[0].DisplayLabels = ["春季", "夏季"];
        DesignerMatrixBehavior.AddMark(matrix);
        DesignerMatrixBehavior.AddMark(matrix);
        matrix.Indicators[1].Color = "#12ab56";
        DesignerMatrixBehavior.AddCondition(matrix, true);
        DesignerMatrixBehavior.AddCondition(matrix, false);
        var reopened = new DesignerState();
        await reopened.OpenJsonAsync(await state.SaveJsonAsync());
        var html = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Null(reopened.ErrorMessage);
        Assert.Contains("春季", html);
        Assert.Contains("夏季", html);
        Assert.Contains("#12ab56", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#fff1d0", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("160", html);
        Assert.Empty(DesignerExpressionReferences.CheckMatrixCondition(reopened.Report, matrix.Name, $"(int){matrix.Name}.ColumnValues[0] == 1"));
        Assert.Contains(DesignerExpressionReferences.CheckMatrixCondition(reopened.Report, matrix.Name, $"{matrix.Name}.ColumnValues[method()] == 1"),
            item => item.Code == "MATRIX_CONDITION_MEMBER_UNSUPPORTED");
    }

    /// <summary>交叉格按列值、行值传递参数，只有当前预览签发的标识可以打开隐藏页。退出后上一次的标识立即失效。</summary>
    [Fact]
    public async Task DetailPageUsesOnlyCurrentPreviewAndOriginalValues()
    {
        var (state, matrix) = Create();
        matrix.ColumnDimensions[0].DisplayLabels = ["第一季", "第二季"];
        state.Report.Parameters.Add(new() { Name = "Pick", Parameters = [new() { Name = "Season" }, new() { Name = "Shop" }] });
        state.Report.Pages.Add(new()
        {
            Name = "Drill", Visible = false, Bands = [new()
            {
                Name = "Selection", Height = 14, Kind = ReportBandKind.ReportTitle,
                Components = [new TextObject { Name = "Chosen", Width = 120, Height = 8, Expression = """ "DETAIL-" + [Parameters.Pick.Season] + "-" + [Parameters.Pick.Shop] """ }],
            }],
        });
        DesignerMatrixBehavior.SetLink(matrix, "detail", new()
        {
            Kind = ReportHyperlinkKind.DetailPage, DetailTarget = "Drill", DetailParameterName = "Pick",
        });
        var html = await state.PreviewHtmlAsync();
        Assert.Null(state.ErrorMessage);
        Assert.DoesNotContain("DETAIL-", html);
        string token = Regex.Match(html, "data-arts-matrix-detail=\"([a-f0-9]{32})\"").Groups[1].Value;
        Assert.NotEmpty(token);
        await state.OpenMatrixDetailAsync("Drill");
        Assert.False(state.InMatrixDetail);
        await state.OpenMatrixDetailAsync(token);
        Assert.Null(state.ErrorMessage);
        Assert.True(state.InMatrixDetail);
        Assert.Contains("DETAIL-1-East", WebUtility.HtmlDecode(state.PreviewHtml));
        Assert.False(state.Report.Pages[1].Visible);
        await state.BackFromMatrixDetailAsync();
        Assert.Null(state.ErrorMessage);
        Assert.False(state.InMatrixDetail);
        await state.OpenMatrixDetailAsync(token);
        Assert.False(state.InMatrixDetail);
    }

    /// <summary>受限事件只有在全部语句、处理程序及离开颜色均可证明时才能转换，其他脚本仍由严格导入拒绝。</summary>
    [Theory]
    [InlineData("", "Red", true)]
    [InlineData("Other.DoSomething();", "Red", false)]
    [InlineData("", "Green", false)]
    public async Task HoverMappingRequiresWholeEventAndOriginalColor(string extra, string leave, bool accepted)
    {
        string xml = $$"""
            <Report><ScriptText>namespace FastReport { public class ReportScript {
            private void Enter(object sender, EventArgs args) {
                TableCell target = sender as TableCell; target.Fill = new SolidFill(Color.Blue); target.Page.Refresh();
                {{extra}}
            }
            private void Leave(object sender, EventArgs args) {
                TableCell cell = sender as TableCell; cell.Fill = new SolidFill(Color.{{leave}}); cell.Page.Refresh();
            }
            } }</ScriptText>
            <ReportPage Name="Main"><ReportTitleBand Name="Title" Height="80">
            <MatrixObject Name="Cross" DataSource="Sales" Width="120" Height="40" AutoSize="false">
              <MatrixRows><Header Expression="[Sales.Row]" Totals="false"/></MatrixRows>
              <MatrixColumns><Header Expression="[Sales.Column]" Totals="false"/></MatrixColumns>
              <MatrixCells><Cell Expression="[Sales.Amount]"/></MatrixCells>
              <TableColumn Width="60"/><TableColumn Width="60"/>
              <TableRow Height="20"><TableCell/><TableCell/></TableRow>
              <TableRow Height="20"><TableCell/><TableCell Fill.Color="Red" Cursor="Hand" Hyperlink.Kind="DetailReport"
              Hyperlink.DetailReportName="chosen.frx" Hyperlink.ReportParameter="Pick" MouseEnterEvent="Enter" MouseLeaveEvent="Leave"/></TableRow>
            </MatrixObject></ReportTitleBand></ReportPage></Report>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        if (!accepted)
        {
            await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, options));
            return;
        }
        var report = await serializer.ReadAsync(input, options);
        using var output = new MemoryStream();
        await serializer.WriteAsync(report, output, new());
        output.Position = 0;
        var matrix = Assert.IsType<MatrixObject>((await serializer.ReadAsync(output, options)).Pages[0].Bands[0].Components[0]);
        Assert.Equal("chosen.frx", matrix.DetailCellLink?.DetailTarget);
        Assert.Equal("Pick", matrix.DetailCellLink?.DetailParameterName);
        Assert.Equal("#0000ff", matrix.HoverBackground, ignoreCase: true);
    }

    /// <summary>按真实编辑顺序在空白页新增 JSON 源、字段和单层行列交叉表，不依赖商业演示文件。</summary>
    private static (DesignerState State, MatrixObject Matrix) Create()
    {
        var state = new DesignerState();
        state.NewBlankReport();
        state.AddDataSource();
        var source = Assert.Single(state.Report.DataSources);
        state.UpdateDataSourceSource(source, """
            [{"Shop":"East","Season":1,"Units":85},{"Shop":"East","Season":1,"Units":75},{"Shop":"West","Season":2,"Units":4}]
            """);
        foreach (var name in new[] { "Shop", "Season", "Units" })
        {
            state.AddDataField(source);
            state.UpdateDataField(source.Fields[^1], field =>
            {
                field.Name = name;
                field.DataType = name == "Shop" ? "String" : "Int32";
            });
        }
        Assert.NotNull(state.AddBand(ReportBandKind.ReportSummary));
        state.AddMatrix();
        var matrix = Assert.IsType<MatrixObject>(state.SelectedComponent);
        var draft = new DesignerMatrixSetup(source)
        {
            Row = "[Data1.Shop]", Column = "[Data1.Season]", Value = "[Data1.Units]",
        };
        Assert.True(draft.Apply(state, matrix));
        return (state, matrix);
    }
}

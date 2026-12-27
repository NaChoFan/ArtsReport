using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>通过正式JSON与布局/HTML核对关系边界，不把静态架构提示冒充实际匹配检查。</summary>
public sealed class DesignerRelationPreviewBoundaryTests
{
    /// <summary>直接字段保留缺键/null区别；显式Path缺失沿既有解析政策为null，父键重复保持首行。</summary>
    [Theory]
    [InlineData("missingChild", "")]
    [InlineData("null", "NULL_PARENT")]
    [InlineData("noMatch", "")]
    [InlineData("duplicate", "FIRST_PARENT")]
    [InlineData("emptyParent", "")]
    [InlineData("missingParent", "")]
    [InlineData("missingPath", "PATH_NULL_PARENT")]
    [InlineData("emptyString", "EMPTY_PARENT")]
    public async Task ActualPreviewExplainsNullMissingAndDuplicateKeys(string scenario, string expected)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); state.Report.DataRelations.Clear();
        bool path = scenario == "missingPath";
        string keyType = scenario == "emptyString" ? "String" : "Int32";
        state.Report.DataSources.Add(new() { Name = "Children", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "ParentId", Path = path ? "Key.Id" : null, DataType = keyType }] });
        state.Report.DataSources.Add(new() { Name = "Parents", Kind = ReportDataSourceKind.Sql, Query = "不执行",
            Fields = [new() { Name = "Id", Path = path ? "Key.Id" : null, DataType = keyType }, new() { Name = "Name" }] });
        state.Report.DataRelations.Add(new() { Name = "ParentLink", ParentDataSourceName = "Parents", ChildDataSourceName = "Children", ParentColumns = "Id", ChildColumns = "ParentId" });
        var page = state.Report.Pages[0]; page.Bands.Clear();
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Children", Height = 10,
            Components = [new TextObject { Name = "RelatedText", Width = 80, Height = 8, Text = "ROW:[Fields.Parents.Name]" }] });
        string children = scenario switch
        {
            "missingChild" or "missingPath" => "[{}]",
            "null" or "missingParent" => "[{\"ParentId\":null}]",
            "noMatch" => "[{\"ParentId\":99}]",
            "emptyString" => "[{\"ParentId\":\"\"}]",
            _ => "[{\"ParentId\":1}]",
        };
        string parents = scenario switch
        {
            "emptyParent" => "[]",
            "missingParent" => "[{\"Name\":\"MISSING_KEY_PARENT\"}]",
            "missingPath" => "[{\"Name\":\"PATH_NULL_PARENT\"}]",
            "duplicate" => "[{\"Id\":1,\"Name\":\"FIRST_PARENT\"},{\"Id\":1,\"Name\":\"SECOND_PARENT\"}]",
            "emptyString" => "[{\"Id\":null,\"Name\":\"NULL_PARENT\"},{\"Id\":\"\",\"Name\":\"EMPTY_PARENT\"}]",
            _ => "[{\"Id\":null,\"Name\":\"NULL_PARENT\"}]",
        };
        using JsonDocument childJson = JsonDocument.Parse(children);
        using JsonDocument parentJson = JsonDocument.Parse(parents);
        string payload = JsonSerializer.Serialize(new { version = 1, dataSources = new { Children = childJson.RootElement, Parents = parentJson.RootElement } });
        var execution = await ReportPreviewData.Parse(state.Report, payload).ResolveAsync(state.Report);
        BasicReportExpressionEvaluator evaluator = new();
        var layout = await new ReportLayoutEngine().LayoutAsync(state.Report, new()
        {
            ExecutionContext = execution,
            EvaluateExpression = (expression, context) => evaluator.Evaluate(expression, new() { ExecutionContext = context }),
        });
        var text = Assert.Single(layout.Pages.SelectMany(item => item.Bands).SelectMany(item => item.Components));
        Assert.Equal("ROW:" + expected, Assert.IsType<TextLayoutContent>(text.Content).Text);
        Assert.True(await state.ApplyPreviewDataAsync(payload));
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage);
        Assert.Contains("ROW:" + expected, html); Assert.DoesNotContain("SECOND_PARENT", html);
        Assert.DoesNotContain("NULL_PARENT", await state.CaptureSavePointAsync());
        Assert.All(state.Report.DataSources, source => Assert.Equal("不执行", source.Query));
    }
}

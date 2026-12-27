using ArtsReport.Tests.Fixtures;
using System.Net;
using System.Reflection;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ArtsReport.Tests.Designer;

/// <summary>矩阵正文角色专用fx的真实Razor、身份及试算/应用/撤销闭环，不代替桌面鼠标验收。</summary>
public sealed class MatrixConditionEditorTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Set(object target, string name, object? value) => target.GetType().GetProperty(name, Flags)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Flags)!.Invoke(target, args);
    private static object? Field(object target, string name) => target.GetType().GetField(name, Flags)!.GetValue(target);
    private static (DesignerState State, DesignerMatrixConditionContext Context) Create(string role = "Detail")
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        state.Report.DataSources.Add(new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行", Fields = [new() { Name = "V", DataType = "Decimal" }] });
        state.Report.Parameters.Add(new() { Name = "Threshold", DataType = "Decimal", DefaultValue = "2" });
        TableCell cell = new() { ConditionalFormats = [new() { Condition = "false", Background = "#fedcba" }] };
        MatrixRowAppearance row = new() { Detail = cell };
        MatrixObject matrix = new() { Name = "Matrix1", DataSourceName = "Rows", Width = 80, Height = 20,
            RowExpression = "[Fields.R]", ColumnExpression = "[Fields.C]", ValueExpression = "[Fields.V]", Appearance = new() };
        string path = "Appearance/Detail/Detail";
        if (role == "Total") { matrix.Appearance.Total = row; path = "Appearance/Total/Detail"; }
        else if (role == "Subtotal") { matrix.Appearance.Subtotals.Add(row); path = "Appearance/Subtotals/1/Detail"; }
        else matrix.Appearance.Detail = row;
        if (role == "ColumnSubtotal") { row.Detail = new(); row.Subtotals.Add(cell); path = "Appearance/Detail/Subtotals/1"; }
        if (role == "ColumnTotal") { row.Detail = new(); row.Total = cell; path = "Appearance/Detail/Total"; }
        var band = new ReportBand { Kind = ReportBandKind.Data, Height = 30, Components = [matrix] };
        page.Bands.Add(band); state.SelectBand(band); state.SelectComponent(matrix);
        return (state, new(matrix, cell, row, path));
    }
    private static ExpressionEditor Expression(DesignerState state, DesignerMatrixConditionContext context)
    {
        ExpressionEditor editor = new(); Set(editor, "State", state); Set(editor, "MatrixConditionContext", context);
        Set(editor, "Value", "false"); return editor;
    }

    /// <summary>矩阵候选没有普通字段、页码或汇总，只保留当前三成员、参数和安全基础示例。</summary>
    [Fact]
    public void CatalogDoesNotBorrowRowsOrOrdinaryAggregates()
    {
        var (state, _) = Create(); var items = DesignerExpressionCatalog.BuildMatrixCondition(state.Report, "Matrix1");
        Assert.Equal(3, items.Count(item => item.Category == "矩阵变量"));
        Assert.Contains(items, item => item.Snippet == "Matrix1.AggregateValue");
        Assert.Contains(items, item => item.Snippet == "[Parameters.Threshold]");
        Assert.DoesNotContain(items, item => item.Category is "字段" or "系统变量" || item.Snippet.Contains("Fields.") || item.Name == "Sum");
    }

    /// <summary>真实属性面板把明细/总计/小计正文角色接到聚合帧UI，不只是独立组件参数测试。</summary>
    [Theory]
    [InlineData("Detail")][InlineData("Total")][InlineData("Subtotal")][InlineData("ColumnSubtotal")][InlineData("ColumnTotal")]
    public async Task ActualInspectorRendersDedicatedMatrixContext(string role)
    {
        var (state, _) = Create(role);
        using var services = new ServiceCollection().AddLogging().AddSingleton(state).AddSingleton<IJSRuntime, NoOpJavaScript>()
            .AddSingleton<IComponentActivator, OpenActivator>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<PropertyInspector>()).ToHtmlString()));
        int start = html.IndexOf("矩阵聚合上下文：Matrix1", StringComparison.Ordinal); Assert.True(start >= 0);
        string section = html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
        Assert.Contains("Matrix1.AggregateValue", section); Assert.DoesNotContain("合成聚合帧JSON", section);
        Assert.DoesNotContain("expression-sample", section); Assert.DoesNotContain("[Fields.V]", section); Assert.DoesNotContain("[Page]", section);
    }

    /// <summary>角色替换/删除/移位、矩阵改名/切换及模式变化后旧草稿不能再提交或试算。</summary>
    [Theory]
    [InlineData("replace")][InlineData("appearance")][InlineData("rowSharedCell")][InlineData("rename")]
    [InlineData("selection")][InlineData("mode")][InlineData("move")]
    public async Task StaleMatrixDraftIsRejected(string change)
    {
        var (state, context) = Create("Subtotal"); var editor = Expression(state, context); int commits = 0;
        Set(editor, "ValueChanged", EventCallback.Factory.Create<string>(new object(), _ => commits++));
        Call(editor, "Open"); Call(editor, "EditDraft", new ChangeEventArgs { Value = "true" });
        switch (change)
        {
            case "replace": context.Row.Detail = new(); break;
            case "appearance": context.Matrix.Appearance = new(); break;
            case "rowSharedCell": context.Matrix.Appearance!.Subtotals[0] = new() { Detail = context.Cell }; break;
            case "rename": context.Matrix.Name = "Renamed"; break;
            case "selection": state.SelectReport(); break;
            case "mode": Set(editor, "MatrixConditionContext", null); break;
            case "move": context.Matrix.Appearance!.Subtotals.Insert(0, new()); break;
        }
        await (Task)Call(editor, "ApplyAsync")!; Assert.Equal(0, commits); Assert.Null(Field(editor, "_draft"));
    }

    /// <summary>真实角色来源即使含规则，表头及行标题也不能用正文条件入口冒充支持。</summary>
    [Fact]
    public void HeaderAndRowTitleDoNotAuthorizeBodyDraft()
    {
        var (state, context) = Create(); var header = new MatrixRowAppearance { Detail = context.Cell }; context.Matrix.Appearance!.Headers.Add(header);
        Assert.False((bool)Call(state, "CanApplyMatrixConditionDraft", state.Report, new DesignerMatrixConditionContext(context.Matrix, context.Cell, header, "Appearance/Headers/1/Detail"))!);
        context.Row.RowHeaders.Add(context.Cell);
        Assert.False((bool)Call(state, "CanApplyMatrixConditionDraft", state.Report, new DesignerMatrixConditionContext(context.Matrix, context.Cell, context.Row, "Appearance/Detail/RowHeaders/1"))!);
    }

    /// <summary>父级迟到回执也复核真实角色，不能仅依赖子fx或组件销毁。</summary>
    [Theory]
    [InlineData("selection")][InlineData("replace")][InlineData("rowSharedCell")][InlineData("move")]
    public async Task ParentCallbackRejectsStaleSource(string change)
    {
        var (state, context) = Create("Subtotal"); MatrixCellAppearanceEditor parent = new(); int commits = 0;
        Set(parent, "State", state); Set(parent, "Cell", context.Cell); Set(parent, "MatrixOwner", context.Matrix);
        Set(parent, "RoleRow", context.Row); Set(parent, "RoleProperty", context.Property); Set(parent, "ConditionsEnabled", true);
        Set(parent, "CellChanged", EventCallback.Factory.Create<TableCell>(new object(), _ => commits++));
        var origin = (state.Report, context.Cell, (DesignerMatrixConditionContext?)context);
        if (change == "selection") state.SelectReport();
        else if (change == "replace") context.Row.Detail = new();
        else if (change == "rowSharedCell") context.Matrix.Appearance!.Subtotals[0] = new() { Detail = context.Cell };
        else context.Matrix.Appearance!.Subtotals.Insert(0, new());
        await (Task)Call(parent, "CommitGuardedConditionsAsync", origin, new List<ReportConditionalFormat> { new() { Condition = "true" } })!;
        Assert.Equal(0, commits); Assert.Equal("false", context.Cell.ConditionalFormats[0].Condition);
    }

    /// <summary>实际fx试算→条件复制→角色父事务→单步撤销/重做→显式数据完整预览，样例不入模板。</summary>
    [Fact]
    public async Task SampleApplyUndoAndFullPreviewUseProductChain()
    {
        var (state, context) = Create(); var owner = state.Report; var rules = context.Cell.ConditionalFormats;
        MatrixCellAppearanceEditor parent = new(); Set(parent, "State", state); Set(parent, "Cell", context.Cell);
        Set(parent, "MatrixOwner", context.Matrix); Set(parent, "RoleRow", context.Row); Set(parent, "RoleProperty", context.Property); Set(parent, "ConditionsEnabled", true);
        PropertyInspector inspector = new(); Set(inspector, "State", state);
        Set(parent, "CellChanged", EventCallback.Factory.Create<TableCell>(new object(), cell => Call(inspector, "UpdateValue", (Action)(() => context.Row.Detail = cell))));
        CellConditionalFormatEditor condition = new(); Set(condition, "Value", rules);
        Set(condition, "ValueChanged", EventCallback.Factory.Create<List<ReportConditionalFormat>>(new object(), formats =>
            (Task)Call(parent, "CommitGuardedConditionsAsync", (owner, context.Cell, (DesignerMatrixConditionContext?)context), formats)!));
        var editor = Expression(state, context);
        Set(editor, "ValueChanged", EventCallback.Factory.Create<string>(new object(), value =>
            (Task)Call(condition, "CommitExpressionAsync", (rules, rules[0], 0, "false"), value)!));
        var sampleResult = await DesignerExpressionSample.EvaluateMatrixConditionAsync(state.Report, context.Matrix.Name, "Matrix1.AggregateValue > 5", "{\"AggregateValue\":7,\"RowIndex\":0,\"ColumnIndex\":0}");
        Assert.True(sampleResult.Succeeded);
        Call(editor, "Open"); Call(editor, "EditDraft", new ChangeEventArgs { Value = "Matrix1.AggregateValue > 5" });
        await (Task)Call(editor, "ApplyAsync")!;
        Assert.Equal("Matrix1.AggregateValue > 5", context.Row.Detail.ConditionalFormats[0].Condition);
        Assert.Equal("false", context.Cell.ConditionalFormats[0].Condition);
        Assert.DoesNotContain("\"RowIndex\":0", await state.CaptureSavePointAsync());
        await state.UndoAsync(); var restored = Assert.IsType<MatrixObject>(state.Report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("false", restored.Appearance!.Detail.Detail.ConditionalFormats[0].Condition);
        await state.RedoAsync(); restored = Assert.IsType<MatrixObject>(state.Report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("Matrix1.AggregateValue > 5", restored.Appearance!.Detail.Detail.ConditionalFormats[0].Condition);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Rows":[{"R":"A","C":"B","V":7}]}}"""));
        Assert.Contains("#fedcba", await state.PreviewHtmlAsync()); Assert.Null(state.ErrorMessage);
    }

    /// <summary>后台打开真实草稿，不执行桌面操作。</summary>
    public sealed class OpenExpression : ExpressionEditor
    {
        /// <inheritdoc />
        protected override void OnInitialized() => typeof(ExpressionEditor).GetMethod("Open", Flags)!.Invoke(this, null);
    }
    private sealed class OpenActivator : IComponentActivator
    {
        /// <inheritdoc />
        public IComponent CreateInstance(Type type) => type == typeof(ExpressionEditor) ? new OpenExpression() : (IComponent)Activator.CreateInstance(type)!;
    }
    private sealed class NoOpJavaScript : IJSRuntime
    {
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        /// <inheritdoc />
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}

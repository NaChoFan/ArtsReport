using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>授权C#组件表达式使用正式主从关系，不在语法重写时读取父行或猜另一张表首行。</summary>
public sealed class CSharpRelationNavigationTests
{
    /// <summary>关系名/父源内部名/当前源前缀按同一关系语义取得两条明细各自父行，不能固定读第一行。</summary>
    [Theory]
    [InlineData("[Fields.ByParent.Amount] + [Fields.Qty]")]
    [InlineData("[Fields.Parents.Amount] + [Fields.Qty]")]
    [InlineData("[Children.ByParent.Amount] + [Fields.Qty]")]
    public async Task AuthorizedPrepareReadsEachActualParent(string expression)
    {
        using Report report = await CreateAsync(expression);
        Assert.Equal(new[] { "21", "12" }, Texts(await report.PrepareAsync()));
    }

    /// <summary>多级父关系和字段返回值的方法不能当作额外关系段，实际缺父行应返回null。</summary>
    [Fact]
    public async Task MultipleParentsValueMembersAndMissingParent()
    {
        using Report report = await CreateAsync("[Fields.ByParent.ByGrand.Label]");
        Assert.Equal(new[] { "Second", "First" }, Texts(await report.PrepareAsync()));
        ((TextObject)report.Document.Pages[0].Bands[0].Components[0]).Expression = "Fields.ByParent.ByGrand.Label.ToUpperInvariant()";
        Assert.Equal(new[] { "SECOND", "FIRST" }, Texts(await report.PrepareAsync()));
        ((TextObject)report.Document.Pages[0].Bands[0].Components[0]).Expression = "[Fields.ByParent.Amount]";
        report.RegisterJsonData("Children", """[{"ParentId":99,"Qty":1}]""");
        Assert.Equal(new[] { "" }, Texts(await report.PrepareAsync()));
    }

    /// <summary>真实运行回调一次即得到值；短路分支不查父行，编译期只读关系和字段声明。</summary>
    [Fact]
    public async Task ResolverRunsOnlyForEvaluatedReference()
    {
        using Report report = await CreateAsync("[Fields.Qty]");
        ReportExecutionContext context = new() { CurrentDataSourceName = "Children", CurrentRow = new(new Dictionary<string, object?> { ["Qty"] = 1 }) };
        int reads = 0; context.ResolveRelatedFieldValue = (source, row, path) => { reads++; Assert.Equal("Children", source); Assert.Same(context.CurrentRow, row); Assert.Equal("ByParent.Amount", path); return 20m; };
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context, ReportHost = new MetadataHost(report.Document) });
        Assert.Equal(true, session.Evaluate("true || Fields.ByParent.Amount > 10")); Assert.Equal(0, reads);
        Assert.Equal(21m, session.Evaluate("Fields.ByParent.Amount + Fields.Qty")); Assert.Equal(1, reads);
        Assert.Equal(20m, await session.EvaluateAsync("await System.Threading.Tasks.Task.FromResult((decimal)Fields.ByParent.Amount)")); Assert.Equal(2, reads);
    }

    /// <summary>别名/注册引用名不能冒充导航关系；禁用关系不触发回调；直接完整行键仍优先。</summary>
    [Fact]
    public async Task InvalidReferencesDoNotGuessRelations()
    {
        using Report report = await CreateAsync("[Fields.Qty]"); var relation = report.Document.DataRelations[0];
        relation.ReferenceName = "StableReference"; report.Document.DataSources[0].Alias = "ParentAlias";
        ReportExecutionContext context = new() { CurrentDataSourceName = "Children", CurrentRow = new() };
        int reads = 0; context.ResolveRelatedFieldValue = (_, _, _) => { reads++; return 20m; };
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context, ReportHost = new MetadataHost(report.Document) });
        Assert.Throws<ReportScriptException>(() => session.Evaluate("Fields.StableReference.Amount"));
        Assert.Throws<ReportScriptException>(() => session.Evaluate("Fields.ParentAlias.Amount")); Assert.Equal(0, reads);
        relation.Enabled = false;
        Assert.Throws<ReportScriptException>(() => session.Evaluate("Fields.ByParent.Amount")); Assert.Equal(0, reads);
        context.CurrentRow.Set("ByParent.Amount", 9m);
        Assert.Equal(9m, session.Evaluate("Fields.ByParent.Amount")); Assert.Equal(0, reads);
    }

    /// <summary>显式其他源前缀不能借当前明细关系绕过活动行门禁，重写本身不触发回调。</summary>
    [Fact]
    public async Task WrongExplicitSourceCannotBorrowCurrentRelation()
    {
        using Report report = await CreateAsync("[Fields.Qty]");
        ReportExecutionContext context = new() { CurrentDataSourceName = "Children", CurrentRow = new() };
        int reads = 0; context.ResolveRelatedFieldValue = (_, _, _) => { reads++; return 20m; };
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context, ReportHost = new MetadataHost(report.Document) });
        Assert.Throws<ReportExpressionException>(() => session.Evaluate("Parents.ByParent.Amount")); Assert.Equal(0, reads);
    }

    /// <summary>父行自身的完整JSON物理Path优先，不能把Customer.Amount误拆成第三张父表导航。</summary>
    [Fact]
    public async Task ParentPhysicalPathUsesFormalNavigator()
    {
        using Report report = await CreateAsync("[Fields.ByParent.Customer.Amount]");
        report.Document.DataSources[0].Fields.Add(new() { Name = "MappedAmount", Path = "Customer.Amount", DataType = "Decimal" });
        report.RegisterJsonData("Parents", """[{"Id":1,"Customer":{"Amount":30}},{"Id":2,"Customer":{"Amount":40}}]""");
        Assert.Equal(new[] { "40", "30" }, Texts(await report.PrepareAsync()));
    }

    private static async Task<Report> CreateAsync(string expression)
    {
        Report report = await Report.FromStringAsync("""
            {"dataSources":[
              {"name":"Parents","kind":"Sql","query":"不执行","fields":[{"name":"Id"},{"name":"GrandId"},{"name":"Amount","dataType":"Decimal"}]},
              {"name":"Children","kind":"Sql","query":"不执行","fields":[{"name":"ParentId"},{"name":"Qty","dataType":"Decimal"}]},
              {"name":"Grand","kind":"Sql","query":"不执行","fields":[{"name":"Id"},{"name":"Label"}]}],
            "dataRelations":[
              {"name":"ByParent","parentDataSourceName":"Parents","childDataSourceName":"Children","parentColumns":"Id","childColumns":"ParentId"},
              {"name":"ByGrand","parentDataSourceName":"Grand","childDataSourceName":"Parents","parentColumns":"Id","childColumns":"GrandId"}],
            "pages":[{"bands":[{"kind":"Data","dataSourceName":"Children","height":8,"components":[{"$type":"text","width":75,"height":6,"expression":"[Fields.Qty]"}]}]}]}
            """);
        ((TextObject)report.Document.Pages[0].Bands[0].Components[0]).Expression = expression;
        report.RegisterJsonData("Parents", """[{"Id":1,"GrandId":1,"Amount":10},{"Id":2,"GrandId":2,"Amount":20}]""");
        report.RegisterJsonData("Children", """[{"ParentId":2,"Qty":1},{"ParentId":1,"Qty":2}]""");
        report.RegisterJsonData("Grand", """[{"Id":1,"Label":"First"},{"Id":2,"Label":"Second"}]""");
        report.AllowScriptExecution = true; return report;
    }

    private static string[] Texts(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
        .Select(item => Assert.IsType<TextLayoutContent>(item.Content).Text).ToArray();

    // 只暴露已显式创建的合成模型，测试不调用宿主行为，也不模拟打印/窗口。
    private sealed class MetadataHost(ReportDocument document) : IReportScriptHost
    {
        /// <inheritdoc />
        public ReportDocument Document => document;
        /// <inheritdoc />
        public bool IsRunning => false;
        /// <inheritdoc />
        public bool Aborted => false;
        /// <inheritdoc />
        public object? GetParameterValue(string name) => throw new NotSupportedException();
        /// <inheritdoc />
        public object? GetVariableValue(string name) => throw new NotSupportedException();
        /// <inheritdoc />
        public void SetParameterValue(string name, object? value) => throw new NotSupportedException();
        /// <inheritdoc />
        public object? FindObject(string name) => throw new NotSupportedException();
        /// <inheritdoc />
        public object? Calc(string expression) => throw new NotSupportedException();
        /// <inheritdoc />
        public object? InvokeMethod(string name, object?[]? arguments) => throw new NotSupportedException();
        /// <inheritdoc />
        public void Abort() => throw new NotSupportedException();
    }
}

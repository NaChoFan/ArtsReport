using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>完整点号字段键从当前行/设计器候选到授权C#预览，不能误读父对象或另一表。</summary>
public sealed class NestedCSharpFieldTests
{
    /// <summary>实际行已有完整物理键时，Fields/显式当前源应按同一键取得精确Decimal。</summary>
    [Theory]
    [InlineData("[Fields.Customer.Amount] + 1")][InlineData("Fields.Customer.Amount + 1")]
    [InlineData("[Rows.Customer.Amount] + 1")][InlineData("fields.customer.amount + 1")]
    public async Task CurrentRowCompleteKeyIsUsed(string expression)
    {
        var context = Context();
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(4m, Assert.IsType<decimal>(session.Evaluate(expression)));
    }

    /// <summary>完整键存在且为null不能退回同名父对象，空值必须按真实C#值返回。</summary>
    [Fact]
    public async Task ExplicitNullKeyDoesNotUseParentObject()
    {
        var context = Context(); context.CurrentRow!.Set("Customer.Amount", null);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Null(session.Evaluate("[Fields.Customer.Amount]"));
        Assert.Equal(true, session.Evaluate("[Fields.Customer.Amount] == null"));
    }

    /// <summary>没有完整键时仍访问真实对象属性；未知子成员不应被猜成字段路径，显式外源仍拒绝。</summary>
    [Fact]
    public async Task ObjectMembersAndWrongSourceProtectionRemain()
    {
        var context = Context(); context.CurrentRow!.Set("Object", new FieldObject());
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(9m, session.Evaluate("Fields.Object.Amount"));
        Assert.Equal("ok", session.Evaluate("Fields.Object.Read()"));
        Assert.Equal("Fields.Customer.Amount", session.Evaluate("\"Fields.Customer.Amount\""));
        Assert.Throws<ReportExpressionException>(() => session.Evaluate("Other.Customer.Amount"));
    }

    /// <summary>解析重写不能试读关系；直接键仍优先，显式关系API仅实际执行时调用一次。</summary>
    [Fact]
    public async Task NoRelationReadsDuringCompleteKeyRewrite()
    {
        var context = Context(); int reads = 0;
        context.ResolveRelatedFieldValue = (_, _, path) => { reads++; Assert.Equal("Parents.Amount", path); return 8m; };
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(4m, session.Evaluate("[Fields.Customer.Amount] + 1")); Assert.Equal(0, reads);
        Assert.Equal(8m, session.Evaluate("Context.GetCurrentFieldValue(\"Parents.Amount\")")); Assert.Equal(1, reads);
    }

    /// <summary>Fields.Parameters形状仍是行键，不能被参数袋同名值劫持，两个命名空间分别读取。</summary>
    [Fact]
    public async Task FieldAndParameterNamespacesStaySeparate()
    {
        var context = Context(); context.CurrentRow!.Set("Parameters.P", 9m); context.Parameters.Set("P", 2m);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(11m, session.Evaluate("[Fields.Parameters.P] + [Parameters.P]"));
    }

    /// <summary>同步/异步都用新绑定行的键集合与值；当前行不再有完整键时必须恢复对象成员语义。</summary>
    [Fact]
    public async Task RebindingDoesNotFreezeCompleteKeys()
    {
        var context = Context();
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        const string expression = "await System.Threading.Tasks.Task.FromResult((decimal)Fields.Customer.Amount)";
        Assert.Equal(3m, await session.EvaluateAsync(expression));
        context.CurrentRow = new(new Dictionary<string, object?> { ["Customer"] = new FieldObject() });
        Assert.Equal(9m, await session.EvaluateAsync(expression));
        context.CurrentRow.Set("Customer.Amount", 8m); Assert.Equal(8m, session.Evaluate("Fields.Customer.Amount"));
    }

    /// <summary>真实重名叶候选用完整Path插入，基础样例/HTML与授权Report正式Prepare必须同为4。</summary>
    [Fact]
    public async Task FieldInsertionWithPhysicalPathReachesAuthorizedReport()
    {
        const string json = """{"Customer":{"Amount":3},"Vendor":{"Amount":9}}""";
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Sql, Query = "不得执行",
            Fields = [new() { Name = "Amount", Path = "Customer.Amount", DataType = "Decimal" }, new() { Name = "Amount", Path = "Vendor.Amount", DataType = "Decimal" }] };
        state.Report.DataSources.Add(source); ReportBand band = new() { Kind = ReportBandKind.Data, Height = 20 }; page.Bands.Add(band); state.SelectBand(band);
        state.AddDataFieldText(source, source.Fields[0]); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("[Rows.Customer.Amount]", text.Expression); Assert.Equal("Rows", band.DataSourceName);
        state.CaptureEditSnapshot(); text.Expression += " + 1"; state.MarkChanged();
        string template = await state.CaptureSavePointAsync();
        var sample = await DesignerExpressionSample.EvaluateAsync(state.Report, "Rows", text.Expression, json);
        Assert.True(sample.Succeeded, sample.Error); Assert.Equal("4", sample.DisplayValue);
        Assert.True(await state.ApplyPreviewDataAsync("{\"version\":1,\"dataSources\":{\"Rows\":[" + json + "]}}"));
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage);
        var displayed = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>());
        Assert.Equal("4", System.Net.WebUtility.HtmlDecode(displayed.Groups["value"].Value));
        Assert.Equal(template, await state.CaptureSavePointAsync());
        using Report report = await Report.FromStringAsync(template); report.RegisterJsonData("Rows", "[" + json + "]"); report.AllowScriptExecution = true;
        var layout = await report.PrepareAsync();
        Assert.Equal("4", string.Concat(layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).Select(item => (item.Content as TextLayoutContent)?.Text)));
        Assert.Equal("Customer.Amount", report.Document.DataSources[0].Fields[0].Path); Assert.Equal("不得执行", source.Query);
    }

    private static ReportExecutionContext Context()
    {
        ReportExecutionContext context = new() { CurrentDataSourceName = "Rows", CurrentRow = new(new Dictionary<string, object?> {
            ["Customer"] = new FieldObject(), ["Customer.Amount"] = 3m }) };
        context.SetTable(new("Rows", [])); context.SetTable(new("Other", [])); return context;
    }

    /// <summary>公开合成对象用于动态成员回归，没有业务getter或外部副作用。</summary>
    public sealed class FieldObject
    {
        /// <summary>返回与点号键不同的值，用于确认优先级。</summary>
        public decimal Amount => 9m;
        /// <summary>返回固定合成文字，测试真实方法调用保持。</summary>
        public string Read() => "ok";
    }
}

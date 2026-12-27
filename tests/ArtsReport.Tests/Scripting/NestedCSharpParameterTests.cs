using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>授权C#表达式按参数袋的完整键取值，不把父节点值误当嵌套动态对象。</summary>
public sealed class NestedCSharpParameterTests
{
    /// <summary>嵌套、方括号、大小写与中文引用都按完整路径保留真实CLR数值。</summary>
    [Theory]
    [InlineData("3 + Parameters.Group.P")][InlineData("3 + [Parameters.Group.P]")]
    [InlineData("3 + parameters.group.p")][InlineData("[Parameters.Group.P]")]
    public async Task CompleteKeyIsResolvedBeforeParentObject(string expression)
    {
        ReportExecutionContext context = new(); context.Parameters.Set("Group", "父节点自身有值"); context.Parameters.Set("Group.P", 4);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(expression == "[Parameters.Group.P]" ? 4 : 7, Assert.IsType<int>(session.Evaluate(expression)));
    }

    /// <summary>嵌套中文路径与字符串插值孔按C#语义执行，文字引用不被扫描替换。</summary>
    [Fact]
    public async Task UnicodeAndInterpolationKeepLiteralText()
    {
        ReportExecutionContext context = new(); context.Parameters.Set("凭证.金额", 4m);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(7m, Assert.IsType<decimal>(session.Evaluate("3 + [Parameters.凭证.金额]")));
        Assert.Equal("Parameters.凭证.金额=4", session.Evaluate("$\"Parameters.凭证.金额={Parameters.凭证.金额}\""));
        Assert.Equal("Parameters.凭证.金额", session.Evaluate("\"Parameters.凭证.金额\""));
    }

    /// <summary>真实参数对象的属性和方法不是参数子定义，保留C#对象语义；Get/Set/TryGet直接调用不被误改。</summary>
    [Fact]
    public async Task ActualObjectMembersAndBagMethodsRemainIntact()
    {
        ReportExecutionContext context = new(); context.Parameters.Set("Obj", new ParameterObject()); context.Parameters.Set("Group.P", 4);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(9, session.Evaluate("Parameters.Obj.Value")); Assert.Equal("ok", session.Evaluate("Parameters.Obj.Read()"));
        Assert.Equal(4, session.Evaluate("Parameters.Get(\"Group.P\")"));
        Assert.Equal(true, session.Evaluate("Parameters.TryGet(\"Group.P\", out var value)"));
        Assert.Equal(8, session.Evaluate("((System.Func<int>)(() => { Parameters.Set(\"Group.P\", 8); return (int)Parameters.Get(\"Group.P\"); }))()"));
        Assert.Equal(8, session.Evaluate("Parameters.Group.P"));
    }

    /// <summary>当前完整键存在时优先于同名对象属性；各次求值读取当前袋，不缓存旧键或值。</summary>
    [Fact]
    public async Task ExactCurrentKeyWinsAndReadsLatestValue()
    {
        ReportExecutionContext context = new(); context.Parameters.Set("Obj", new ParameterObject()); context.Parameters.Set("Obj.Value", 4);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(4, session.Evaluate("Parameters.Obj.Value")); context.Parameters.Set("Obj.Value", 8);
        Assert.Equal(8, session.Evaluate("Parameters.Obj.Value"));
        context.Parameters.Set("Group.P", 6); Assert.Equal(6, session.Evaluate("Parameters.Group.P"));
    }

    /// <summary>其他宿主对象中的Parameters属性不属于保留根；完整参数值自身的属性/方法仍由C#执行。</summary>
    [Fact]
    public async Task ForeignRootsAndReturnedValueMembersAreNotCaptured()
    {
        ReportExecutionContext context = new(); context.Parameters.Set("Group.P", "abcd");
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync(
            "var host = new { Parameters = new { Group = new { P = 99 } } };", new() { AllowScriptExecution = true, ExecutionContext = context });
        Assert.Equal(99, session.Evaluate("host.Parameters.Group.P"));
        Assert.Equal(4, session.Evaluate("Parameters.Group.P.Length"));
        Assert.Equal("ABCD", session.Evaluate("Parameters.Group.P.ToUpperInvariant()"));
    }

    /// <summary>异步求值同样经过完整键重写，重新绑定运行上下文不能被旧表达式缓存锁定。</summary>
    [Fact]
    public async Task AsyncEvaluationUsesCurrentCompleteKey()
    {
        ReportExecutionContext context = new(); context.Parameters.Set("Group.P", 4);
        using var session = await new CSharpReportScriptEngine().CreateSessionAsync("", new() { AllowScriptExecution = true, ExecutionContext = context });
        const string expression = "await System.Threading.Tasks.Task.FromResult((int)Parameters.Group.P)";
        Assert.Equal(4, await session.EvaluateAsync(expression));
        session.Context = new(); session.Context.Parameters.Set("Group.P", 8);
        Assert.Equal(8, await session.EvaluateAsync(expression));
    }

    /// <summary>实际Report授权模板直接使用原失败表达式，默认/覆盖/保留实例调用及完整Layout严格为7/11。</summary>
    [Fact]
    public async Task AuthorizedReportUsesNestedSyntaxWithoutApiWorkaround()
    {
        using Report report = await Report.FromStringAsync("""
            {"parameters":[{"name":"Group","parameters":[{"name":"P","dataType":"Int32","defaultValue":"4"}]}],
            "pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[{"$type":"text","width":70,"height":6,"expression":"3 + [Parameters.Group.P]"}]}]}]}
            """);
        report.AllowScriptExecution = true;
        Assert.Equal("7", Text(await report.PrepareAsync())); Assert.Equal(4, report.GetParameterValue("Group.P"));
        report.SetParameterValue("Group.P", 8); Assert.Equal("11", Text(await report.PrepareAsync()));
        Assert.Equal("4", report.GetParameter("Group.P")!.DefaultValue);
    }

    /// <summary>供真实动态调用的公开合成对象，不包含业务数据或外部I/O。</summary>
    public sealed class ParameterObject
    {
        /// <summary>返回合成属性值，确认未声明子参数时仍可读对象属性。</summary>
        public int Value => 9;
        /// <summary>返回固定文字，确认原方法调用不被改写为参数键。</summary>
        public string Read() => "ok";
    }

    private static string Text(ReportLayoutDocument layout) => string.Concat(layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(item => (item.Content as TextLayoutContent)?.Text));
}

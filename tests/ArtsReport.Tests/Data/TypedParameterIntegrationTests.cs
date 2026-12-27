using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Data;

/// <summary>真实Report接入入口的默认类型、显式覆盖与脚本/准备一致性，无窗口或设备操作。</summary>
public sealed class TypedParameterIntegrationTests
{
    private const string Template = """
        {"parameters":[{"name":"Group","parameters":[{"name":"P","dataType":"Int32","defaultValue":"4"}]}],
        "pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[{"$type":"text","width":70,"height":6,"expression":"3 + [Parameters.Group.P]"}]}]}]}
        """;

    /// <summary>两种直接读取均返回Int32，Prepare与脚本/参数袋亦不能退回字符串；读取不改模板。</summary>
    [Fact]
    public async Task DirectScriptAndPreparedValuesAgree()
    {
        using Report report = await Report.FromStringAsync(Template);
        Assert.Equal(4, Assert.IsType<int>(report.GetParameterValue("group.p")));
        Assert.Equal(4, Assert.IsType<int>(report.GetVariableValue("Group.P")));
        var script = Assert.IsType<object[]>(await report.ExecuteScriptAsync("""
            return new object[] { Report.GetParameterValue("Group.P"), Report.GetVariableValue("Group.P"), Parameters.Get("Group.P") };
            """));
        Assert.All(script, value => Assert.Equal(4, Assert.IsType<int>(value)));
        Assert.Equal("7", Text(await report.PrepareAsync()));
        Assert.Equal(4, Assert.IsType<int>(report.GetParameterValue("Group.P")));
        Assert.Equal("4", report.GetParameter("Group.P")!.DefaultValue);
    }

    /// <summary>Int64、Decimal及布尔按声明类型返回，不以字符串比较代替真实类型断言。</summary>
    [Theory]
    [InlineData("System.Int64", "9007199254740993", typeof(long))]
    [InlineData("Decimal?", "1.25", typeof(decimal))]
    [InlineData("Boolean", "false", typeof(bool))]
    public async Task DirectScalarTypesAreNotStrings(string type, string text, Type expected)
    {
        using Report report = await Report.FromStringAsync(Template);
        var parameter = report.GetParameter("Group.P")!; parameter.DataType = type; parameter.DefaultValue = text;
        object? value = report.GetParameterValue("Group.P"); Assert.NotNull(value); Assert.Equal(expected, value.GetType());
        Assert.Equal(ReportParameterDefaultValue.Parse(parameter), value);
    }

    /// <summary>保留显式null/整数/String原类型，不对宿主覆盖擅自转换，不把覆盖写入模板。</summary>
    [Theory]
    [InlineData(null)][InlineData(8)][InlineData("8")]
    public async Task ExplicitOverridesKeepTheirClrTypes(object? value)
    {
        using Report report = await Report.FromStringAsync(Template);
        report.SetParameterValue("Group.P", value);
        Assert.Equal(value, report.GetParameterValue("Group.P")); Assert.Equal(value, report.GetVariableValue("Group.P"));
        Assert.Equal("4", report.GetParameter("Group.P")!.DefaultValue);
    }

    /// <summary>无覆盖时非法默认值直接读取明确拒绝且不泄露值；缺失参数仍返回null。</summary>
    [Fact]
    public async Task InvalidDefaultAndUnknownParameterStayDistinct()
    {
        using Report report = await Report.FromStringAsync(Template);
        report.GetParameter("Group.P")!.DefaultValue = "SYNTHETIC_PRIVATE_DEFAULT";
        var error = Assert.Throws<FormatException>(() => report.GetParameterValue("Group.P"));
        Assert.Contains("默认值", error.Message); Assert.DoesNotContain("SYNTHETIC_PRIVATE_DEFAULT", error.ToString());
        Assert.Throws<FormatException>(() => report.GetVariableValue("Group.P")); Assert.Null(report.GetParameterValue("Missing"));
        report.SetParameterValue("Group.P", 8); Assert.Equal(8, report.GetParameterValue("Group.P"));
        // 单项覆盖读取不触发整个模板验证；完整Prepare仍须先验证全部默认定义，不能被覆盖掩盖。
        var prepareError = await Assert.ThrowsAsync<FormatException>(() => report.PrepareAsync());
        Assert.DoesNotContain("SYNTHETIC_PRIVATE_DEFAULT", prepareError.ToString());
    }

    /// <summary>脚本未改动默认值时不固化覆盖，后续改默认文本或类型立即反映到直接读取。</summary>
    [Fact]
    public async Task UnchangedScriptDefaultDoesNotFreezeType()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.ExecuteScriptAsync("return Report.GetParameterValue(\"Group.P\");");
        var parameter = report.GetParameter("Group.P")!; parameter.DefaultValue = "5";
        Assert.Equal(5, Assert.IsType<int>(report.GetParameterValue("Group.P")));
        parameter.DataType = "String"; Assert.Equal("5", Assert.IsType<string>(report.GetVariableValue("Group.P")));
        Assert.Equal("35", Text(await report.PrepareAsync()));
    }

    /// <summary>授权模板脚本/Start事件/Prepare及保留实例的空闲方法共用类型化参数，改默认后不读旧快照。</summary>
    [Fact]
    public async Task AuthorizedTemplateAndRetainedMethodSeeCurrentTypes()
    {
        using Report report = await Report.FromStringAsync(Template);
        report.Document.ScriptCode = """object ReadDefault() { return Report.GetVariableValue("Group.P"); }""";
        // 授权模板保留原来的3 + [Parameters.Group.P]，不再用API表达式替换来绕开嵌套重写缺口。
        report.AllowScriptExecution = true;
        report.StartReport += (_, _) =>
        {
            Assert.Equal(4, Assert.IsType<int>(report.GetParameterValue("Group.P")));
            Assert.Equal(4, Assert.IsType<int>(report.Calc("Parameters.Get(\"Group.P\")")));
        };
        Assert.Equal("7", Text(await report.PrepareAsync()));
        Assert.Equal(4, Assert.IsType<int>(report.InvokeMethod("ReadDefault", null)));
        var parameter = report.GetParameter("Group.P")!; parameter.DefaultValue = "5";
        Assert.Equal(5, Assert.IsType<int>(report.InvokeMethod("ReadDefault", null)));
        Assert.Equal(5, Assert.IsType<int>(report.GetParameterValue("Group.P")));
        parameter.DataType = "String";
        Assert.Equal("5", Assert.IsType<string>(report.InvokeMethod("ReadDefault", null)));
        Assert.Equal("5", Assert.IsType<string>(report.GetVariableValue("Group.P")));
    }

    /// <summary>脚本显式改写保留null/数值原类型，下一次直接读取和Prepare不被默认值覆盖。</summary>
    [Fact]
    public async Task ScriptWritesRemainRuntimeOverrides()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.ExecuteScriptAsync("Parameters.Set(\"Group.P\", 8m); return 0;");
        Assert.Equal(8m, Assert.IsType<decimal>(report.GetParameterValue("Group.P")));
        Assert.Equal("11", Text(await report.PrepareAsync()));
        await report.ExecuteScriptAsync("Report.SetParameterValue(\"Group.P\", null); return 0;");
        Assert.Null(report.GetVariableValue("Group.P")); Assert.Equal("", Text(await report.PrepareAsync()));
        Assert.Equal("4", report.GetParameter("Group.P")!.DefaultValue);
    }

    private static string Text(ReportLayoutDocument layout) => string.Concat(layout.Pages.SelectMany(page => page.Bands)
        .SelectMany(band => band.Components).Select(item => (item.Content as TextLayoutContent)?.Text));
}

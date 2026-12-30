using System.Text;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>从业务门面验证数据契约不因输出格式改变，全部打印操作使用内存替身。</summary>
public sealed class ReportBindingGuardTests
{
    private const string Template = """
        {"name":"Sales","parameters":[{"name":"Caption","defaultValue":"Sales"}],
         "dataSources":[{"name":"Items","fields":[{"name":"Name"},{"name":"Amount","dataType":"Decimal"}]}],
         "totals":[{"name":"Sales","totalType":"Sum","expression":"[Fields.Amount]","evaluatorBandName":"Details","printOnBandName":"Summary"}],
         "pages":[{"name":"Page","bands":[{"name":"Details","kind":"Data","height":10,"dataSourceName":"Items"},
            {"name":"Summary","kind":"ReportSummary","height":10,"components":[{"$type":"text","name":"Total",
            "width":60,"height":8,"expression":"[Totals.Sales]","numberFormat":{"decimalDigits":2}}]}]}]}
        """;

    /// <summary>少一行或整列缺失都必须在写文件和提交前失败，提示可操作且不泄露业务值。</summary>
    /// <param name="rows">含拼写错误的脱敏销售明细。</param>
    /// <param name="index">缺字段的首行序号，从一开始。</param>
    [Theory]
    [InlineData("""[{"Amout":30,"Name":"私人内容"},{"Amount":12}]""", 1)]
    [InlineData("""[{"Amount":30},{"Amout":12}]""", 2)]
    [InlineData("""[{"Amout":30},{"Amout":12}]""", 1)]
    public async Task MissingTotalNeverReachesOutput(string rows, int index)
    {
        var printer = new LayoutPrintRecorder();
        using Report report = new(printing: printer);
        await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", rows);
        using MemoryStream stream = new();
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(async () =>
        {
            await report.PrepareAsync();
            await report.ExportAsync(RenderFormat.Pdf, stream);
        });
        Assert.Contains("Items", error.Message);
        Assert.Contains($"第 {index} 行", error.Message);
        Assert.Contains("Amount", error.Message);
        Assert.Contains("Amout", error.Message);
        Assert.DoesNotContain("私人内容", error.Message);
        Assert.Equal(0, stream.Length);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrintAsync());
        Assert.Empty(printer.Jobs);
        Assert.False(report.IsPrepared);
    }

    /// <summary>数字为零、空表与显式空值都不等于列名拼错，非汇总列允许缺失。</summary>
    /// <param name="rows">合法输入。</param>
    /// <param name="expected">HTML 中的合计值。</param>
    [Theory]
    [InlineData("""[{"Amount":30},{"amount":12}]""","42.00")]
    [InlineData("""[{"Amount":null},{"Amount":12}]""","12.00")]
    [InlineData("[]","0.00")]
    [InlineData("""[{"Amount":0}]""","0.00")]
    public async Task ValidTotalsRemainAvailable(string rows, string expected)
    {
        using var report = await Report.FromStringAsync(Template);
        report.RegisterJsonData("Items", rows);
        var html = await report.RenderAsync(RenderFormat.Html);
        Assert.Contains(expected, Encoding.UTF8.GetString(html.Content));
    }

    /// <summary>严格模式先检查参数，再检查非汇总列。兼容模式显式保留旧报表的空值语义。</summary>
    [Fact]
    public async Task ModesDistinguishOptionalInputsAndIncorrectNames()
    {
        using var report = await Report.FromStringAsync(Template);
        report.BindingMode = ReportBindingMode.Strict;
        report.RegisterJsonData("Items", """[{"Amount":2}]""");
        var column = await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync());
        Assert.Contains("Name", column.Message);
        report.SetParameter("Capton", "绝不能显示的值");
        var parameter = await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync());
        Assert.Contains("Capton", parameter.Message);
        Assert.Contains("Caption", parameter.Message);
        Assert.DoesNotContain("绝不能显示", parameter.Message);
        report.BindingMode = ReportBindingMode.Compatible;
        report.RegisterJsonData("Items", """[{"Amout":12}]""");
        Assert.NotEmpty((await report.PrepareAsync()).Pages);
    }

    /// <summary>显式规则补充默认汇总列，不要求所有展示列。规则独立于数组、大小写和数据内容。</summary>
    [Fact]
    public async Task RequiredFieldsAreScopedAndCanBeRemoved()
    {
        using var report = await Report.FromStringAsync(Template);
        string[] required = ["name", "Name"];
        report.SetRequiredFields("items", required);
        required[0] = "Changed";
        report.RegisterJsonData("Items", """[{"Amount":12}]""");
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync());
        Assert.Contains("Name", error.Message);
        report.RegisterJsonData("Items", """[{"Name":null,"Amount":12}]""");
        Assert.NotEmpty((await report.PrepareAsync()).Pages);
        report.RegisterJsonData("Items", """[{"Name":"A"}]""");
        Assert.Contains("Amount", (await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync())).Message);
        report.RegisterJsonData("Items", "[]");
        report.SetRequiredFields("Items", "Nme");
        Assert.Contains("Name", (await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync())).Message);
        report.SetRequiredFields("Items");
        report.RegisterJsonData("Items", """[{"Amount":12}]""");
        Assert.NotEmpty((await report.PrepareAsync()).Pages);
    }

    /// <summary>兼容策略只跳过隐式检查，明确声明的列保留约束，清空文档同时清空显式规则。</summary>
    [Fact]
    public async Task ExplicitInputsApplyEvenInCompatibleModeUntilClear()
    {
        using var report = await Report.FromStringAsync(Template);
        report.BindingMode = ReportBindingMode.Compatible;
        report.SetRequiredFields("Items", "Name");
        report.RegisterJsonData("Items", """[{"Amount":12}]""");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync());
        report.Clear();
        await report.LoadFromStringAsync(Template);
        report.RegisterJsonData("Items", """[{"Amount":12}]""");
        Assert.NotEmpty((await report.PrepareAsync()).Pages);
    }

    /// <summary>显式表名前缀沿用同一校验。再次准备失败须清理上一份可打印结果。</summary>
    [Fact]
    public async Task QualifiedTotalsFailBeforePublishingStalePages()
    {
        using var report = await Report.FromStringAsync(Template.Replace("Fields.Amount", "Items.Amount"));
        report.RegisterJsonData("Items", """[{"Name":"A","Amount":8}]""");
        await report.PrepareAsync();
        report.RegisterJsonData("Items", """[{"Name":"A","Amout":8}]""");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.RenderAsync(RenderFormat.Pdf));
        Assert.False(report.IsPrepared);
    }
}

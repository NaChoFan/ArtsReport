using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>核对官方非正虚线项替换1的FRX适配规则，保护通用模型、规范长周期和严格FPX边界。</summary>
public sealed class FrxDashReplacementTests
{
    /// <summary>FRX读取先原位替换有限非正项，再沿既有资源边界规范；相位、奇偶和往返不能靠过滤改变。</summary>
    /// <param name="raw">真实FRX属性。</param><param name="expected">独立列出的规范节奏。</param>
    [Theory]
    [InlineData("0,2", "1,2")][InlineData("-1,2", "1,2")][InlineData("-0,2", "1,2")]
    [InlineData("2,0,-3", "2,1,1,2,1,1")][InlineData("0;-5;0;2", "1,1,1,2")][InlineData("0 0", "1,1")]
    [InlineData("NaN,0,2,Infinity,-3", "1,2,1,1,2,1")][InlineData(".05,200,0,-1", ".1,100,1,1")]
    public async Task ReadAndRoundTripReplaceNonpositiveItemsWithoutShiftingPhase(string raw, string expected)
    {
        ReportDocument report = await Read(raw); Assert.Equal(Numbers(expected), Line(report).DashPattern);
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(report, output, new()); output.Position = 0;
        XElement element = XDocument.Load(output).Descendants("LineObject").Single(); Assert.Equal(Numbers(expected), Numbers(element.Attribute("DashPattern")!.Value));
        output.Position = 0; Assert.Equal(Numbers(expected), Line(await new FrxReportTemplateSerializer().ReadAsync(output, new())).DashPattern);
    }

    /// <summary>调用方直接写FRX也适用官方规则；适配器不能就地修改用户的可变模型集合。</summary>
    /// <param name="raw">用户模型中的原始节奏。</param><param name="expected">FRX中应保存的规范值。</param>
    [Theory][InlineData("0,2", "1,2")][InlineData("-1,2,0,3", "1,2,1,3")][InlineData("0,0", "1,1")][InlineData("-2,3,4", "1,3,4,1,3,4")]
    public async Task WriterUsesSameRuleWithoutMutatingSource(string raw, string expected)
    {
        double[] values = Numbers(raw); LineObject line = new() { Name = "Line", Width = 20, Height = 5, DashPattern = values.ToList() };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Height = 20, Components = [line] }] }] };
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(report, output, new()); output.Position = 0;
        Assert.Equal(Numbers(expected), Numbers(XDocument.Load(output).Descendants("LineObject").Single().Attribute("DashPattern")!.Value));
        Assert.Equal(values, line.DashPattern);
    }

    /// <summary>正常有限正值、空值与未支持的非有限/非法词保持既有行为，不冒称商业边界已核验。</summary>
    /// <param name="raw">输入属性。</param><param name="expected">原规则下的对照。</param>
    [Theory][InlineData("1,2", "1,2")][InlineData("1,2,3", "1,2,3,1,2,3")][InlineData("", "")]
    [InlineData("NaN,Infinity,bad", "")][InlineData(".01,200", ".1,100")]
    public async Task ExistingValidAndUnsupportedTokenControlsRemainStable(string raw, string expected) => Assert.Equal(Numbers(expected), Line(await Read(raw)).DashPattern);

    /// <summary>替换后的31项原周期展开为62项，连续往返不能经IEnumerable丢掉长规范周期的识别。</summary>
    [Fact]
    public async Task ReplacedOddLongCycleIsIdempotentAcrossFrxRoundTrips()
    {
        double[] source = Enumerable.Range(1, 31).Select(value => value == 16 ? 0d : value).ToArray();
        double[] half = Enumerable.Range(1, 31).Select(value => value == 16 ? 1d : value).ToArray(); double[] expected = [..half, ..half];
        ReportDocument report = await Read(string.Join(",", source));
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(expected, Line(report).DashPattern); using MemoryStream saved = new();
            await new FrxReportTemplateSerializer().WriteAsync(report, saved, new()); saved.Position = 0;
            report = await new FrxReportTemplateSerializer().ReadAsync(saved, new());
        }
    }

    /// <summary>FRX适配不扩义通用JSON/模型规则；正式准备依旧通过原工厂过滤非正项。</summary>
    [Fact]
    public void CoreNormalizationAndPrimitiveFactoryKeepTheirExistingContract()
    {
        double[] raw = [-1, 2, 0, 3]; Assert.Equal(new[] { 2d, 3d }, LineDashPattern.Normalize(raw));
        Assert.Equal(new[] { 2d, 3d }, ReportPrimitiveContentFactory.CreateLine(new() { DashPattern = raw.ToList() }).DashPattern);
    }

    /// <summary>准备文件不是模板：FPX非法非正项继续在恢复前拒绝，不能被新FRX容错掩盖。</summary>
    /// <param name="raw">非法准备属性。</param>
    [Theory][InlineData("1,0,2")][InlineData("1,-1,2")][InlineData("1,-0,2")]
    public async Task FpxPreparedValidationStillRejectsNonpositiveItems(string raw)
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes($"<preparedreport><pages><ReportPage><DataBand><LineObject Name='Bad' DashPattern='{raw}'/></DataBand></ReportPage></pages></preparedreport>"));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input)); Assert.Equal("Bad", error.Data["FpxObjectName"]);
    }

    /// <summary>FPX写出虽然复用FRX元素创建，也必须拒绝非法布局，不能让模板容错进入准备协议。</summary>
    /// <param name="invalid">准备布局中的非正项。</param>
    [Theory][InlineData(0)][InlineData(-1)]
    public async Task FpxWriterStillRejectsInvalidPreparedDashWithoutWriting(double invalid)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width=100, Height=100, Bands=[new() { Components=[new() {
            ComponentKind=nameof(LineObject), SourceName="Bad", Bounds=new(5,6,40,10), Content=new LineLayoutContent { DashPattern=[1,invalid,2] } }] }] }] };
        using MemoryStream output = new(); await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(output, layout, "严格准备协议")); Assert.Equal(0, output.Length);
    }

    /// <summary>通过正式公开序列化入口读取最小FRX，不调用私有解析方法。</summary>
    /// <param name="pattern">可为空的真实属性值。</param><returns>加载后的报告模型。</returns>
    private static async Task<ReportDocument> Read(string pattern)
    {
        XElement xml = new("Report", new XElement("ReportPage", new XAttribute("Name", "Page"), new XElement("ReportTitleBand", new XAttribute("Name", "Title"), new XAttribute("Height", "75.6"),
            new XElement("LineObject", new XAttribute("Name", "Line"), new XAttribute("Width", "75.6"), new XAttribute("Height", "18.9"), new XAttribute("DashPattern", pattern)))));
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString())); return await new FrxReportTemplateSerializer().ReadAsync(input, new());
    }
    /// <summary>读取夹具唯一的真实线条模型。</summary>
    private static LineObject Line(ReportDocument report) => Assert.IsType<LineObject>(Assert.Single(Assert.Single(report.Pages).Bands).Components.Single());
    /// <summary>解析独立期望常量，不过滤、替换或复制输入项。</summary>
    /// <param name="csv">仅含合法十进制常量的期望或模型源。</param><returns>按原位返回数值。</returns>
    private static double[] Numbers(string csv) => csv.Length == 0 ? [] : csv.Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
}

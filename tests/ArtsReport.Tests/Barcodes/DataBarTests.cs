using System.Security.Cryptography;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Barcodes;

/// <summary>验证 GS1 DataBar 各变体的标准向量、输入边界、模板和预览支持。</summary>
public sealed class DataBarTests
{
    /// <summary>比对经 ZXing-C++ 3.2.2 独立编码和 PNG 回读验证的图案，包含分隔行、补位和保护条。</summary>
    /// <param name="kind">选定的码制。</param>
    /// <param name="value">原始 GTIN 或括号式字段。</param>
    /// <param name="width">单行实际模块数或矩阵列数。</param>
    /// <param name="rows">单行编码为零，多行包括重复的行高和分隔。</param>
    /// <param name="expected">将每个模块写成一个 0 或 1 字节后的摘要。</param>
    [Theory]
    [InlineData(BarcodeKind.Gs1DataBarLimited, "09506000134352", 79, 0, "60FB7F9D10BC2DE2486422C5C656B429398BD04A900431F3B2828364BBF42B09")]
    [InlineData(BarcodeKind.Gs1DataBarTruncated, "09506000134352", 96, 13, "ED991AC3249CEEC979A8932EDBC84AC85B55F5C51E9B93DE336BDDDF7A804942")]
    [InlineData(BarcodeKind.Gs1DataBarLimited, "1999999999999", 79, 0, "6BDF33B251CC10B9BB299B1EA019D908751B0CEEE7872B723098BCE3A6F8CB82")]
    [InlineData(BarcodeKind.Gs1DataBarStacked, "(01)09506000134352", 50, 13, "E408F4784B2A58815937FAE809BD23F5E52C0ECC6E53DA20126C9DA96F6F861B")]
    [InlineData(BarcodeKind.Gs1DataBarStackedOmnidirectional, "09506000134352", 50, 69, "4937E138EC72F4B3F5DE91724BDE18F6B6DF8825B293E6FFAE2DFC7CB0EB4522")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)09506000134352", 134, 0, "03E225C2A652D1F14224F07BE510BE418CAE774C36DF6369D9B8E334CCE0556F")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(10)a", 102, 0, "5A7A5CFD689044CBB20603AC8A44CE715A2700A98E7BEE4A8E0F6CF7B026560F")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)09506000134352(10)LOT7", 200, 0, "254AD07DF1EE146DE31F41F8BC6433600564070F62B3282686FD1BB38F325D90")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3103)032767", 151, 0, "9DB7432C6F1D6A18BE29785D8B92874720BBA139697EBC43D84895833A28CBF7")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3203)000123", 151, 0, "989CFB1FC361CE9FD6B5409FE5CE649394AE213CB466F458D6E4A9A17078305D")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3101)099999", 200, 0, "029DA0E58D77239CF91289F959D6871209BC113B404225670A2584F3A55B740E")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3105)033333(15)261230", 200, 0, "5E203184FE05E373B785998B16378DCA65C846770FF02DDB6E1CC8D7FD0579D4")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3200)000123(17)260400", 200, 0, "DB29A0669D791F3293F17796C5E6058532A2D9FCBE3A578245577FAF3FF1C0DE")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3922)795", 183, 0, "08F54C5AD7833156B391CF6D1F4EA1BFD778822DC5A097D5138396E35135DC30")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)90012345678908(3932)9781234(10)abc", 281, 0, "CD3B7DBAE74B57D970E5FA37A5CB04E3F5FAB12C4502F27B4BC78B7B8AC0D1D7")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(10)123", 53, 71, "21D5607DADE6087260A82600AE2A209852630ABB33CE641422C6E26A78F70AE0")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(01)09506000134352", 102, 71, "AF05D7D7B6FA71A9492BA49EB75595C18D6A69CCEF8B835937236A3ABD6AA400")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(01)09506000134352(10)LOT7(21)SN1", 102, 108, "FE810B2D3B104828AA75572C283624BF7F8FAC668A4B39BFD3E7C02D621698F1")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(01)09506000134352(240)AAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", 102, 219, "18E78CD4EF39009BF4752C12D362386BDD357C441FF71D2F83C6F0A4537BA26A")]
    public void MatchesVerifiedSymbol(BarcodeKind kind, string value, int width, int rows, string expected)
    {
        var result = BarcodePatternGenerator.CreateContent(new BarcodeObject { Kind = kind }, value);
        Assert.Null(result.DiagnosticMessage);
        Assert.Equal(rows, result.MatrixRows);
        Assert.Equal(rows == 0 ? 0 : width, result.MatrixSize);
        Assert.Equal(width * Math.Max(1, rows), result.Modules.Count);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(result.Modules.Select(bit => (byte)(bit ? 1 : 0)).ToArray())));
        Assert.True(BarcodePngEncoder.TryEncode(result, out _));
    }

    /// <summary>错误校验位、超限字段、错误首位和未授权字符集均不得生成可误扫的伪码。</summary>
    /// <param name="kind">待验证的码制。</param>
    /// <param name="value">错误或超范围的原始值。</param>
    [Theory]
    [InlineData(BarcodeKind.Gs1DataBarLimited, "2000000000000")]
    [InlineData(BarcodeKind.Gs1DataBarTruncated, "09506000134353")]
    [InlineData(BarcodeKind.Gs1DataBarLimited, "00000000000001")]
    [InlineData(BarcodeKind.Gs1DataBarStacked, "950600013435")]
    [InlineData(BarcodeKind.Gs1DataBarStackedOmnidirectional, "(01)09506000134353")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "(01)09506000134353(10)LOT7")]
    [InlineData(BarcodeKind.Gs1DataBarExpanded, "09506000134352")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(10)中文")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(10)LOT7 ")]
    [InlineData(BarcodeKind.Gs1DataBarExpandedStacked, "(01)09506000134352(10)AAAAAAAAAAAAAAAAAAAA(21)BBBBBBBBBBBBBBBBBBBB")]
    public void RejectsInvalidInputs(BarcodeKind kind, string value)
    {
        var result = BarcodePatternGenerator.CreateContent(new BarcodeObject { Kind = kind }, value);
        Assert.NotNull(result.DiagnosticMessage);
        Assert.Empty(result.Modules);
        Assert.Equal(0, result.MatrixSize);
        Assert.False(BarcodePngEncoder.TryEncode(result, out _));
    }

    /// <summary>截短型重复相同的商品条空，固定 13X 高度，拒绝接收不同高度或列数的错误快照。</summary>
    [Fact]
    public void TruncatedRetainsOmnidirectionalBarsAtMinimumHeight()
    {
        var source = new BarcodeObject { Kind = BarcodeKind.Gs1DataBarTruncated };
        var symbol = BarcodePatternGenerator.CreateContent(source, "0950600013435");
        source.Kind = BarcodeKind.Gs1DataBar;
        var omni = BarcodePatternGenerator.CreateContent(source, "(01)09506000134352");
        Assert.Equal(96 * 13, symbol.Modules.Count);
        foreach (var row in symbol.Modules.Chunk(96)) Assert.Equal(omni.Modules, row);
        Assert.False(BarcodeModuleMetrics.IsValidMatrix(symbol.Kind, 96, 96 * 12));
        Assert.False(BarcodeModuleMetrics.IsValidMatrix(symbol.Kind, 95, 95 * 13));
    }

    /// <summary>从真实 FRX 加载各变体，分别保存为原生、JSON 和 XML 模板，再核对 FPX 及 HTML 中的行列。</summary>
    [Fact]
    public async Task PreservesTemplatesAndPreparedRows()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "gs1-databar.frx");
        BarcodeKind[] expected = [BarcodeKind.Gs1DataBarExpanded, BarcodeKind.Gs1DataBarExpandedStacked,
            BarcodeKind.Gs1DataBarStackedOmnidirectional, BarcodeKind.Gs1DataBarStacked, BarcodeKind.Gs1DataBarLimited, BarcodeKind.Gs1DataBarTruncated];
        var templates = new ReportTemplateService([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using FileStream file = File.OpenRead(path);
        var template = await templates.LoadAsync(file, path);
        foreach (string name in new[] { "codes.artsreport.json", "codes.artsreport.xml", "codes.frx" })
        {
            using var stream = new MemoryStream();
            await templates.SaveAsync(stream, name, template);
            stream.Position = 0;
            var reopened = await templates.LoadAsync(stream, name);
            Assert.Equal(expected, reopened.Pages[0].Bands[0].Components.Cast<BarcodeObject>().Select(code => code.Kind));
        }

        using var report = new Report();
        await report.LoadAsync(path);
        await report.PrepareAsync();
        var before = report.PreparedPages!.Pages[0].Bands[0].Components.Select(c => Assert.IsType<BarcodeLayoutContent>(c.Content)).ToArray();
        using var snapshot = new MemoryStream();
        await report.SavePreparedAsync(snapshot);
        snapshot.Position = 0;
        using var loaded = new Report();
        await loaded.LoadPreparedAsync(snapshot);
        var after = loaded.PreparedPages!.Pages[0].Bands[0].Components.Select(c => Assert.IsType<BarcodeLayoutContent>(c.Content)).ToArray();
        Assert.Equal(expected, after.Select(c => c.Kind));
        Assert.Equal(new[] { (0, 0), (102, 108), (50, 69), (50, 13), (0, 0), (96, 13) }, after.Select(c => (c.MatrixSize, c.MatrixRows)));
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i].Modules, after[i].Modules);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("viewBox=\"0 0 102 108\"", html);
        Assert.Contains("viewBox=\"0 0 50 69\"", html);
        Assert.Contains("viewBox=\"0 0 50 13\"", html);
        Assert.Contains("viewBox=\"0 0 96 13\"", html);
    }
}

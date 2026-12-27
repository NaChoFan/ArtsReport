using System.Security.Cryptography;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Barcodes;

/// <summary>验证方形 ECC 200 编码、容量边界和模板转换。</summary>
public sealed class DataMatrixEncodingTests
{
    /// <summary>锁定经 ZXing.Net 解码核对过的全部方形规格，含多区域及不等长交错块。</summary>
    /// <param name="capacity">恰好填满该规格的 ASCII 数据码字数。</param>
    /// <param name="size">含定位框的边长。</param>
    /// <param name="digest">按行以零或一表示每个模块所得的摘要。</param>
    [Theory]
    [InlineData(3, 10, "938E1BBE9F8D935B8953814AC452BE34D7C433A3AA89E112DD505CDC81206516")]
    [InlineData(5, 12, "64BC88169F0FF96D8496640858DD0738495B30C5363E806CD561DEA505C38A73")]
    [InlineData(8, 14, "CFBCE5ED70A555190A49C404C0926385576D5BA154ED1F82990D69603E87CEB5")]
    [InlineData(12, 16, "C0F3D21FA0489F2D4C350CA197821ED8C6997B416B8CC0DD97A8891BA76A6BA6")]
    [InlineData(18, 18, "E043E07617C0B112CEA80EB2737D1441DBD90D4FD62CA0080354F7A2E2F07D25")]
    [InlineData(22, 20, "41B1C24F0BC2E65B17772EC4BF7D0BA11E64D559DED2C582031347D5B8D119EC")]
    [InlineData(30, 22, "86CBECD6D0100C3AB761011BEA9803403868A4911241E2E980EF16C79EC2C1EB")]
    [InlineData(36, 24, "95076F120725147CE33D3A7B8EDEC3D60864B6F925D893AFF513D18CF2099F3E")]
    [InlineData(44, 26, "39375A7A362393B6CBCA1AA162BE0A61D941AA525E3D0360E66445C69F0E217F")]
    [InlineData(62, 32, "F0FC7A6FABDA9AD5B3B5CFB7371276985A17D1472A1A2C9E0283349E8C09363F")]
    [InlineData(86, 36, "786702584AD73C984E88939D0FBF4921D6EA4C09816D9331778F0F537BFAF04B")]
    [InlineData(114, 40, "F14428E784E1CE5C1518A5F84D6324B4B15CD1015A14C7896C48C2F1BA23542B")]
    [InlineData(144, 44, "2536FF59CBABFAA2F64A641DE1340A3EA5D936325217E146A4FE721F8BB3B6FC")]
    [InlineData(174, 48, "A58556568CEBAC4187F7D326DE104484609ACCC92A23DD67AC387B3F21F58DD8")]
    [InlineData(204, 52, "4F02267860944D7358D5A36EE26C116386B3F880C201B173D04C40FB228D3904")]
    [InlineData(280, 64, "6CB0CFA6E67721286E0B5FB242F8FD6AA6AF3308900CCC5DF23154425FA3F021")]
    [InlineData(368, 72, "A5CF0DD2B3D342C8CB5A7E34C54A2C0E3C790A9DB54230D034AAEC4ED3065940")]
    [InlineData(456, 80, "F594A8A23959052011B83AC39DADD03D3C14D3B171F89487649C41AA5F3A7D77")]
    [InlineData(576, 88, "A14D6BC731422181CC48F96720F04B94B7050082FE6DD927B927E756FFDD6C0B")]
    [InlineData(696, 96, "219D6E5BC29AB856A795FC5703D7A924D972C0EF2CA5B0970A6E8431AC8D3215")]
    [InlineData(816, 104, "5A601C25709D15756148B72583479F5B84906238A0A8912905B3EA773266CEB6")]
    [InlineData(1050, 120, "10FEF8F0452E3A86958F913A7704743CBDB943BAA3B63E929CE2A5DBF943E80F")]
    [InlineData(1304, 132, "CC96D34EE19B1DDC45EAA7B8D78774FD5EAC87133E07D7554F4EF6D5905DB2AB")]
    [InlineData(1558, 144, "424B52ABBF19F4FC270722F3CC961AE7128AC490AF5EA23BA3212846F0391223")]
    public void AllSquareSizesPreserveVerifiedModules(int capacity, int size, string digest)
    {
        string text = string.Concat(Enumerable.Repeat("aBc!zD_?", 200))[..capacity];
        BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.DataMatrix }, text);
        Assert.Null(result.DiagnosticMessage);
        Assert.Equal(size, result.MatrixSize);
        Assert.Equal(size * size, result.Modules.Count);
        Assert.Equal(digest, Convert.ToHexString(SHA256.HashData(result.Modules.Select(bit => (byte)(bit ? 1 : 0)).ToArray())));
        // 读取导出图片的实际宽度，扣除两侧各四个静区模块后每个模块仍应至少四像素。
        Assert.True(BarcodePngEncoder.TryEncode(result, out byte[] png));
        int pixels = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        Assert.True(pixels >= (size + 8) * 4);
    }

    /// <summary>数字对压缩可容纳 3116 位，超出任意一个码字、或要求 FNC1 时均不得产生误导的条码。</summary>
    [Fact]
    public void NumericCapacityAndUnsupportedInput()
    {
        BarcodeObject code = new() { Kind = BarcodeKind.DataMatrix };
        Assert.Equal(144, BarcodePatternGenerator.CreateContent(code, new string('1', 3116)).MatrixSize);
        foreach (string value in new[] { new string('1', 3117), new string('A', 1559), new string('批', 260), "&1;0109506000134352" })
        {
            BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(code, value);
            Assert.Empty(result.Modules);
            Assert.Contains("Data Matrix", result.DiagnosticMessage);
        }
    }

    /// <summary>导入原生 Datamatrix 后跨三种模板格式保存，验证数字对压缩和中文正文均能继续编码。</summary>
    [Fact]
    public async Task DataMatrixSampleRoundTripsAllFormats()
    {
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using FileStream file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "data-matrix.frx"));
        ReportDocument source = await templates.LoadAsync(file, "codes.frx");
        foreach (string name in new[] { "codes.artsreport.xml", "codes.artsreport.json", "codes.frx" })
        {
            using MemoryStream stream = new();
            await templates.SaveAsync(stream, name, source);
            stream.Position = 0;
            ReportDocument reopened = await templates.LoadAsync(stream, name);
            BarcodeObject[] codes = reopened.Pages[0].Bands[0].Components.Cast<BarcodeObject>().ToArray();
            Assert.All(codes, code => Assert.Equal(BarcodeKind.DataMatrix, code.Kind));
            Assert.Equal(new[] { "123456", "批次 A20261226" }, codes.Select(code => code.Value));
            Assert.Equal(new[] { 10, 20 }, codes.Select(code => BarcodePatternGenerator.CreateContent(code, code.Value).MatrixSize));
        }
    }
}

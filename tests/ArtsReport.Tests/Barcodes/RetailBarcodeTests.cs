using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Barcodes;

/// <summary>验证商品码、包装码与附加码的模块、校验、三种模板往返和最终条码快照。</summary>
public sealed class RetailBarcodeTests
{
    /// <summary>核对宿主自动校验位、扩展样张和明确空值的区别。不会覆写录入的正文。</summary>
    /// <param name="definition">只读的条码定义片段。</param>
    /// <param name="expected">原版可读号码，空串表示必须保留空值诊断。</param>
    /// <returns>读取样张并核对模块和标注的任务。</returns>
    [Theory]
    [InlineData("Barcode='EAN13' Angle='90'", "0000123456784")]
    [InlineData("Barcode='EAN13' Text='1234567890123'", "1234567890128")]
    [InlineData("Barcode='EAN8'", "12345670")]
    [InlineData("Barcode='UPC-E0' Text='1234567'", "01234565")]
    [InlineData("Barcode='ITF-14'", "00000123456784")]
    [InlineData("Barcode='Supplement 2'", "12")]
    [InlineData("Barcode='Pharmacode'", "12345678")]
    [InlineData("Barcode='Pharmacode' Text=''", "")]
    public async Task WebDefaultsPreserveTheDistinctionBetweenNoTextAndExplicitEmptyText(string definition, string expected)
    {
        string source = $"""
            <Report><ReportPage Name="Paper"><ReportTitleBand Name="Header" Height="140">
            <BarcodeObject Name="Symbol" Width="120" Height="110" {definition}/>
            </ReportTitleBand></ReportPage></Report>
            """;
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RestoreNativeWebDefaults = true });
        var code = Assert.IsType<BarcodeObject>(report.Pages[0].Bands[0].Components[0]);
        string before = code.Value;
        var content = ReportPrimitiveContentFactory.CreateBarcode(code, before);
        Assert.Equal(expected, content.Value);
        Assert.Equal(before, code.Value);
        Assert.Equal(definition.Contains("Angle=", StringComparison.Ordinal) ? 90 : 0, content.Angle);
        Assert.Equal(expected.Length == 0, content.Modules.Count == 0);
        Assert.Equal(expected.Length == 0, content.DiagnosticMessage is not null);
    }

    /// <summary>比对 UPC-E 的独立 ZXing 模块、两类附加码的奇偶与分隔符，以及药品包装码的读取方向。</summary>
    /// <param name="kind">模板选定的编码类型。</param>
    /// <param name="value">完整或省略校验位的输入。</param>
    /// <param name="expected">从左到右的深浅模块，不含静区。</param>
    [Theory]
    [InlineData(BarcodeKind.UpcE0, "123450", "101011001100100110111101001110101110010001101010101")]
    [InlineData(BarcodeKind.UpcE0, "0123451", "101011001100100110100001001110101100010011001010101")]
    [InlineData(BarcodeKind.UpcE0, "0123452", "101011001100110110111101010001101100010011011010101")]
    [InlineData(BarcodeKind.UpcE0, "0123453", "101011001100110110111101001110101100010111101010101")]
    [InlineData(BarcodeKind.UpcE0, "0123454", "101011001100110110111101010001101100010011101010101")]
    [InlineData(BarcodeKind.UpcE0, "01234558", "101011001100100110100001010001101100010111001010101")]
    [InlineData(BarcodeKind.UpcE1, "123455", "101001100100110110100001010001101100010111001010101")]
    [InlineData(BarcodeKind.UpcE1, "1123459", "101001100100100110100001001110101110010001011010101")]
    [InlineData(BarcodeKind.Supplement2, "00", "10110001101010001101")]
    [InlineData(BarcodeKind.Supplement2, "05", "10110001101010111001")]
    [InlineData(BarcodeKind.Supplement2, "02", "10110100111010010011")]
    [InlineData(BarcodeKind.Supplement2, "03", "10110100111010100001")]
    [InlineData(BarcodeKind.Supplement5, "52495", "10110111001010010011010011101010001011010110001")]
    [InlineData(BarcodeKind.Pharmacode, "3", "1001")]
    [InlineData(BarcodeKind.Pharmacode, "4", "100111")]
    [InlineData(BarcodeKind.Pharmacode, "5", "111001")]
    public void EncodesExactPattern(BarcodeKind kind, string value, string expected)
    {
        BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(new() { Kind = kind }, value);
        Assert.Null(result.DiagnosticMessage);
        Assert.Equal(expected, string.Concat(result.Modules.Select(bit => bit ? '1' : '0')));
    }

    /// <summary>校验位错误、非 ASCII 数字、错误系统前缀和越界值只产生明确诊断，禁止生成另一个号码。</summary>
    /// <param name="kind">需要约束输入的码制。</param>
    /// <param name="value">不符合对应规则的正文。</param>
    [Theory]
    [InlineData(BarcodeKind.Ean8, "９６３８５０７")]
    [InlineData(BarcodeKind.Ean13, "6901234567891")]
    [InlineData(BarcodeKind.UpcA, "0360X0029145")]
    [InlineData(BarcodeKind.UpcE0, "01234559")]
    [InlineData(BarcodeKind.UpcE1, "0123455")]
    [InlineData(BarcodeKind.Supplement2, "005")]
    [InlineData(BarcodeKind.Supplement5, "A1234")]
    [InlineData(BarcodeKind.Itf14, "10012345000018")]
    [InlineData(BarcodeKind.Pharmacode, "2")]
    [InlineData(BarcodeKind.Pharmacode, "131071")]
    public void RejectsInvalidCode(BarcodeKind kind, string value)
    {
        BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(new() { Kind = kind }, value);
        Assert.Empty(result.Modules);
        Assert.NotNull(result.DiagnosticMessage);
    }

    /// <summary>ITF-14 自动按 GTIN 补充末位，完整值与标准交叉 25 码共享同一模块实现。</summary>
    [Fact]
    public void Itf14CompletesChecksum()
    {
        BarcodeLayoutContent expected = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.Interleaved2Of5 }, "10012345000017");
        Assert.NotEmpty(expected.Modules);
        foreach (string value in new[] { "1001234500001", "10012345000017" })
        {
            Assert.Equal(expected.Modules, BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.Itf14 }, value).Modules);
        }
    }

    /// <summary>原生属性读取后通过三种模板另存并重开，检查等级、码制、内容和实际 FRX 的单字母写法。</summary>
    [Fact]
    public async Task RetailSampleRoundTripsAllFormats()
    {
        ReportTemplateService templates = new([new JsonReportTemplateSerializer(), new XmlReportTemplateSerializer(), new FrxReportTemplateSerializer()]);
        using FileStream file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "retail-barcodes.frx"));
        ReportDocument source = await templates.LoadAsync(file, "codes.frx");
        BarcodeObject[] codes = source.Pages[0].Bands[0].Components.Cast<BarcodeObject>().ToArray();
        Assert.Equal(Enum.GetValues<QrErrorCorrectionLevel>(), codes.Take(4).Select(code => code.QrErrorCorrection));
        Assert.Equal(new[] { BarcodeKind.UpcE0, BarcodeKind.Supplement2, BarcodeKind.UpcE1, BarcodeKind.Supplement5, BarcodeKind.Itf14, BarcodeKind.Pharmacode, BarcodeKind.Gs1Code128 },
            codes.Skip(4).Select(code => code.Kind));
        foreach (string name in new[] { "codes.artsreport.xml", "codes.artsreport.json", "codes.frx" })
        {
            using MemoryStream stream = new();
            await templates.SaveAsync(stream, name, source);
            if (name == "codes.frx")
            {
                XDocument xml = XDocument.Parse(Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF'));
                Assert.Equal(new[] { "L", "M", "Q", "H" }, xml.Descendants("BarcodeObject").Take(4).Select(node => (string?)node.Attribute("Barcode.ErrorCorrection") ?? "L"));
            }
            stream.Position = 0;
            ReportDocument reopened = await templates.LoadAsync(stream, name);
            BarcodeObject[] saved = reopened.Pages[0].Bands[0].Components.Cast<BarcodeObject>().ToArray();
            Assert.Equal(codes.Select(code => (code.Kind, code.Value, code.QrErrorCorrection)), saved.Select(code => (code.Kind, code.Value, code.QrErrorCorrection)));
        }
    }

    /// <summary>旧版的长纠错名称保留，原生 Expression 可覆盖静态占位文字，错误的等级必须指出属性。</summary>
    [Fact]
    public async Task LegacyLevelAndNativeExpressionSurvive()
    {
        const string xml = """<Report><ReportPage><ReportTitleBand><BarcodeObject Name="Example" Barcode="QR Code" Text="fallback" Expression="[Fields.Id]" Barcode.ErrorCorrection="Quartile" /></ReportTitleBand></ReportPage></Report>""";
        ReportTemplateService templates = new([new FrxReportTemplateSerializer()]);
        using MemoryStream valid = new(Encoding.UTF8.GetBytes(xml));
        ReportDocument source = await templates.LoadAsync(valid, "codes.frx");
        BarcodeObject code = Assert.IsType<BarcodeObject>(source.Pages[0].Bands[0].Components[0]);
        Assert.Equal(QrErrorCorrectionLevel.Quartile, code.QrErrorCorrection);
        Assert.Equal("[Fields.Id]", code.Expression);
        using MemoryStream invalid = new(Encoding.UTF8.GetBytes(xml.Replace("Quartile", "99", StringComparison.Ordinal)));
        ReportTemplateSerializationException error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => templates.LoadAsync(invalid, "codes.frx"));
        Assert.Contains("Barcode.ErrorCorrection", error.ToString());
    }

    /// <summary>复合条码表达式在另存和重开后依然作为整体求值，保留备用正文及既有单字段、静态条码写法。</summary>
    [Fact]
    public async Task CompositeExpressionRoundTripsWithoutChangingSimpleText()
    {
        const string xml = """
            <Report><ReportPage Name="P"><DataBand Name="B" DataSource="Items" Height="100">
              <BarcodeObject Name="Mixed" Barcode="QR Code" Text="[fallback]" Expression="[Items.Lot] + &quot;[Fields.Keep]&quot; + [Items.Serial]" />
              <BarcodeObject Name="Simple" Barcode="Code128" Text="[Items.Lot]" />
              <BarcodeObject Name="Literal" Barcode="Code128" Text="12345" />
              <BarcodeObject Name="Arithmetic" Barcode="Code128" Text="fallback" Expression="1 + 2" />
            </DataBand></ReportPage></Report>
            """;
        ReportTemplateService templates = new([new FrxReportTemplateSerializer()]);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportDocument source = await templates.LoadAsync(input, "codes.frx");
        using MemoryStream output = new();
        await templates.SaveAsync(output, "codes.frx", source);
        output.Position = 0;
        XElement[] elements = XDocument.Load(output).Descendants("BarcodeObject").ToArray();
        Assert.Equal("[fallback]", (string?)elements[0].Attribute("Text"));
        Assert.Equal("[Items.Lot] + \"[Fields.Keep]\" + [Items.Serial]", (string?)elements[0].Attribute("Expression"));
        Assert.Equal("[Items.Lot]", (string?)elements[1].Attribute("Text"));
        Assert.Null(elements[1].Attribute("Expression"));
        Assert.Equal("12345", (string?)elements[2].Attribute("Text"));
        Assert.Null(elements[2].Attribute("Expression"));
        Assert.Equal("1 + 2", (string?)elements[3].Attribute("Expression"));
        output.Position = 0;
        ReportDocument reopened = await templates.LoadAsync(output, "codes.frx");
        BarcodeObject[] codes = reopened.Pages[0].Bands[0].Components.Cast<BarcodeObject>().ToArray();
        Assert.Equal("[Fields.Lot] + \"[Fields.Keep]\" + [Fields.Serial]", codes[0].Expression);
        Assert.Equal("[fallback]", codes[0].Value);
        Assert.Equal("[Fields.Lot]", codes[1].Expression);
        Assert.Null(codes[2].Expression);
        Assert.Equal("1 + 2", codes[3].Expression);
    }

    /// <summary>所有补充的线性条码和矩阵条码均应能冻结和原样还原。</summary>
    /// <param name="kind">模板使用的码制。</param>
    /// <param name="value">可实际编码的业务示例。</param>
    [Theory]
    [InlineData(BarcodeKind.Ean8, "9638507")]
    [InlineData(BarcodeKind.UpcA, "03600029145")]
    [InlineData(BarcodeKind.Interleaved2Of5, "1234")]
    [InlineData(BarcodeKind.Code93, "ABC")]
    [InlineData(BarcodeKind.Codabar, "A123B")]
    [InlineData(BarcodeKind.UpcE0, "123455")]
    [InlineData(BarcodeKind.UpcE1, "123455")]
    [InlineData(BarcodeKind.Supplement2, "05")]
    [InlineData(BarcodeKind.Supplement5, "52495")]
    [InlineData(BarcodeKind.Itf14, "10012345000017")]
    [InlineData(BarcodeKind.Pharmacode, "131070")]
    [InlineData(BarcodeKind.Gs1Code128, "(01)09506000134352(10)LOT7(21)SN1")]
    [InlineData(BarcodeKind.DataMatrix, "Data Matrix 中文")]
    public async Task PreparedBarcodePreservesModules(BarcodeKind kind, string value)
    {
        using Report report = await Report.FromStringAsync("""{"name":"条码快照","pages":[{"name":"P"}]}""");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 20,
            Components = [new BarcodeObject { Name = "Code", Kind = kind, Value = value, Width = 60, Height = 20 }] });
        await report.PrepareAsync();
        BarcodeLayoutContent before = Assert.IsType<BarcodeLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.NotEmpty(before.Modules);
        using MemoryStream snapshot = new();
        await report.SavePreparedAsync(snapshot);
        snapshot.Position = 0;
        using Report loaded = new();
        await loaded.LoadPreparedAsync(snapshot);
        BarcodeLayoutContent after = Assert.IsType<BarcodeLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(kind, after.Kind);
        Assert.Equal(value, after.Value);
        Assert.Equal(before.MatrixSize, after.MatrixSize);
        Assert.Equal(before.Modules, after.Modules);
    }
}

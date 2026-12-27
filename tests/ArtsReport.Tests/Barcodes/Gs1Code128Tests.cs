using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Layout.Barcodes;

namespace ArtsReport.Tests.Barcodes;

/// <summary>区分 GS1-128 的业务标识符、FNC1 与普通 Code 128 的可见字符。</summary>
public sealed class Gs1Code128Tests
{
    /// <summary>只有 GS1 预定义长度表中的字段可以直接连接后续标识符，单看字段最小和最大长度不足以判断。</summary>
    [Fact]
    public void SeparatesFixedFieldsOutsidePredefinedLengthTable()
    {
        const string value = "(3203)000123(3942)1025(3951)010001(402)00000000000000000(21)X";
        var data = Gs1Codewords.Parse(value, 100, "GS1", out var diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal("320300012339421025\u001D3951010001\u001D40200000000000000000\u001D21X", data);
    }

    /// <summary>不同 GS1 载体均在生成码字前拒绝错误的日期、商品号、物流单元号、全球位置码和金额格式。</summary>
    /// <param name="value">应当拒绝的字段序列。</param>
    [Theory]
    [InlineData("(00)000000000000000001")]
    [InlineData("(01)09506000134353")]
    [InlineData("(02)09506000134353")]
    [InlineData("(410)0000000000001")]
    [InlineData("(17)230229")]
    [InlineData("(13)260031")]
    [InlineData("(16)261301")]
    [InlineData("(11)260431")]
    [InlineData("(3932)840")]
    [InlineData("(3922)12.34")]
    [InlineData("(3206)000123")]
    public void RejectsIncorrectCheckDigitsDatesAndFormats(string value)
    {
        foreach (var kind in new[] { BarcodeKind.Gs1Code128, BarcodeKind.Gs1DataMatrix, BarcodeKind.Gs1DataBarExpanded, BarcodeKind.Gs1DataBarExpandedStacked })
        {
            var result = BarcodePatternGenerator.CreateContent(new BarcodeObject { Kind = kind }, value);
            Assert.NotNull(result.DiagnosticMessage);
            Assert.Empty(result.Modules);
        }
    }

    /// <summary>保留闰日及允许省略日的 YYMM00，并验证英制重量和含币种价格可由各载体直接编码。</summary>
    /// <param name="value">已核对的合法字段。</param>
    [Theory]
    [InlineData("(11)240229(17)260400")]
    [InlineData("(01)90012345678908(3203)001234(3932)840795")]
    [InlineData("(00)000000000000000000(410)0000000000000")]
    public void AcceptsValidStructuredValues(string value)
    {
        foreach (var kind in new[] { BarcodeKind.Gs1Code128, BarcodeKind.Gs1DataMatrix, BarcodeKind.Gs1DataBarExpanded, BarcodeKind.Gs1DataBarExpandedStacked })
        {
            var result = BarcodePatternGenerator.CreateContent(new BarcodeObject { Kind = kind }, value);
            Assert.Null(result.DiagnosticMessage);
            Assert.NotEmpty(result.Modules);
        }
    }

    /// <summary>固定长度字段后直接接下个标识，变长字段后仅在还有后续字段时写入功能码字 102。</summary>
    [Fact]
    public void UsesFunctionCodeForVariableFieldsOnly()
    {
        List<int>? fixedFields = Gs1Codewords.Create("(01)09506000134352(17)271231", out string? diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal(new[] { 105, 102, 1, 9, 50, 60, 0, 13, 43, 52, 17, 27, 12, 31 }, fixedFields);
        List<int>? variableFields = Gs1Codewords.Create("(10)1234(21)56", out diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal(new[] { 105, 102, 10, 12, 34, 102, 21, 56 }, variableFields);
    }

    /// <summary>字母批号通过 B 码集编码，后缀日期可切回 C，普通 Code 128 仍按字面值输出括号且没有 FNC1。</summary>
    [Fact]
    public void SeparatesMixedDataAndKeepsPlainCode128()
    {
        const string value = "(10)LOT(17)271231";
        List<int>? words = Gs1Codewords.Create(value, out string? diagnostic);
        Assert.Null(diagnostic);
        Assert.Equal(new[] { 105, 102, 10, 100, 44, 47, 52, 102, 99, 17, 27, 12, 31 }, words);
        BarcodeLayoutContent plain = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.Code128 }, value);
        BarcodeLayoutContent gs1 = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.Gs1Code128 }, value);
        Assert.Null(plain.DiagnosticMessage);
        Assert.Null(gs1.DiagnosticMessage);
        Assert.Equal(value, gs1.Value);
        Assert.Equal(((value.Length + 2) * 11) + 13, plain.Modules.Count);
        Assert.Equal(((words!.Count + 1) * 11) + 13, gs1.Modules.Count);
        Assert.NotEqual(plain.Modules, gs1.Modules);
    }

    /// <summary>48 字符限制计入标识符和字段间分隔符，起始 FNC1 与可读括号不计入。</summary>
    [Fact]
    public void PayloadLimitIncludesOnlyDataAndSeparators()
    {
        string value = "(240)" + new string('A', 30) + "(10)123456789012";
        Assert.NotNull(Gs1Codewords.Create(value, out string? diagnostic));
        Assert.Null(diagnostic);
        Assert.Null(Gs1Codewords.Create(value + "3", out diagnostic));
        Assert.Contains("48", diagnostic);
    }

    /// <summary>无效字段不允许静默回退到普通 Code 128 或猜测边界。</summary>
    /// <param name="value">缺失括号、非法标识符、不合法字段长度或字符。</param>
    [Theory]
    [InlineData("10LOT")]
    [InlineData("(10)")]
    [InlineData("(01)123")]
    [InlineData("(17)ABC123")]
    [InlineData("(10)LOT\u001D(21)SERIAL")]
    [InlineData("(9999)UNKNOWN")]
    [InlineData("(37)123456789")]
    [InlineData("(21)批号")]
    public void RejectsInvalidElements(string value)
    {
        BarcodeLayoutContent result = BarcodePatternGenerator.CreateContent(new() { Kind = BarcodeKind.Gs1Code128 }, value);
        Assert.Empty(result.Modules);
        Assert.Contains("GS1-128", result.DiagnosticMessage);
    }
}

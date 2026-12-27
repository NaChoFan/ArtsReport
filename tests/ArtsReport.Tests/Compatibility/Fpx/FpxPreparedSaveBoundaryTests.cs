using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Integration;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>准备保存的元数据及分配前限额保护，不访问设备或UI。</summary>
public sealed class FpxPreparedSaveBoundaryTests
{
    /// <summary>所有内存写入口先检查限额，越界不扩容、不改变已完成内容，精确边界可写。</summary>
    [Theory]
    [InlineData("array")]
    [InlineData("span")]
    [InlineData("byte")]
    [InlineData("arrayAsync")]
    [InlineData("memoryAsync")]
    public async Task OutputBudgetChecksBeforeWritingEveryOverload(string kind)
    {
        using FpxOutputBuffer buffer = new(8); buffer.Write(new byte[8]); Assert.Equal(8, buffer.Length);
        switch (kind)
        {
            case "array": Assert.Throws<InvalidDataException>(() => buffer.Write(new byte[1], 0, 1)); break;
            case "span": Assert.Throws<InvalidDataException>(() => buffer.Write(new byte[1].AsSpan())); break;
            case "byte": Assert.Throws<InvalidDataException>(() => buffer.WriteByte(1)); break;
            case "arrayAsync": await Assert.ThrowsAsync<InvalidDataException>(() => buffer.WriteAsync(new byte[1], 0, 1, default)); break;
            default: await Assert.ThrowsAsync<InvalidDataException>(() => buffer.WriteAsync(new byte[1].AsMemory()).AsTask()); break;
        }
        Assert.Equal(8, buffer.Length); Assert.Equal(8, buffer.Position);
    }

    /// <summary>构造过程中逐对象计费，不先分配整份超量DOM再做限制；未通过不能动输出流。</summary>
    [Fact]
    public async Task WriterStopsOversizedObjectGraphBeforeOutput()
    {
        LayoutComponent text = new() { ComponentKind = "TextObject", Content = new TextLayoutContent(), Bounds = new(0, 0, 10, 5) };
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = Enumerable.Repeat(text, 10_000).ToList() }] }] };
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(output, layout, "bounded"));
        Assert.Equal(new byte[] { 42 }, output.ToArray()); Assert.True(output.CanWrite);
    }

    /// <summary>产品元数据须完整且类型正确，不会把坏日期/页码/布尔/数值误恢复为成功快照。</summary>
    [Theory]
    [InlineData("ArtsReport.DateTimeKind='Utc'")]
    [InlineData("ArtsReport.DateTimeTicks='0' ArtsReport.DateTimeKind='99'")]
    [InlineData("ArtsReport.DateTimeTicks='-1' ArtsReport.DateTimeKind='Utc'")]
    [InlineData("ArtsReport.DateTimeTicks='9223372036854775807' ArtsReport.DateTimeKind='Utc'")]
    [InlineData("ArtsReport.TimeSpanTicks='9223372036854775808'")]
    [InlineData("ArtsReport.NumericValue='NaN'")]
    [InlineData("ArtsReport.NumericValue='Infinity'")]
    [InlineData("ArtsReport.FontFamilyNull='maybe'")]
    [InlineData("ArtsReport.PreserveText='maybe'")]
    public async Task RejectsMalformedTypedMetadataWithObjectLocation(string attributes)
    {
        using Report report = new(); using MemoryStream good = Input("<preparedreport><pages/></preparedreport>"); await report.LoadPreparedAsync(good);
        var old = report.PreparedPages;
        using MemoryStream bad = Input("<preparedreport><pages><ReportPage><DataBand><TextObject " + attributes + "/></DataBand></ReportPage></pages></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(bad));
        Assert.Same(old, report.PreparedPages); Assert.NotNull(error.Data["FpxObjectName"]); Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) > 0);
    }

    /// <summary>新快照版本/无效页码不得按当前版本猜测，页码必须为正整数。</summary>
    [Theory]
    [InlineData("<preparedreport ArtsReport.SnapshotVersion='999'><pages/></preparedreport>")]
    [InlineData("<preparedreport><pages><ReportPage ArtsReport.PageNumber='0'/></pages></preparedreport>")]
    [InlineData("<preparedreport><pages><ReportPage ArtsReport.LogicalPageNumber='1.5'/></pages></preparedreport>")]
    public async Task RejectsUnknownSnapshotVersionAndInvalidPageNumbers(string xml)
    { using MemoryStream input = Input(xml); await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input)); }

    /// <summary>业务原值不套几何数值1000000上限；只限制有限数，不把大金额默默截断。</summary>
    [Fact]
    public async Task TypedNumericMetadataIsNotClampedToGeometryLimit()
    {
        using MemoryStream input = Input("<preparedreport><pages><ReportPage><DataBand><TextObject Text='display' ArtsReport.NumericValue='1e99' ArtsReport.PreserveText='false'/></DataBand></ReportPage></pages></preparedreport>");
        var result = await new FpxPreparedLayoutReader().ReadAsync(input); var value = Assert.IsType<TextLayoutContent>(result.Layout.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(1e99, value.NumericValue); Assert.False(value.PreserveText);
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));
}

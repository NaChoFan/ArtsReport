using System.Text;
using System.Xml.Linq;
using System.Buffers.Binary;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>自编原生图片/资源协议夹具，测试正式准备文件入口，不冒充商业程序集输出。</summary>
public sealed class FpxPictureTests
{
    internal static string Png()
    {
        using SKBitmap bitmap = new(8, 6); bitmap.Erase(SKColors.Red);
        using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    /// <summary>共享资源索引恢复真实图片，不访问原ImageLocation、不执行数据表达式。</summary>
    [Fact]
    public async Task NativeIndexedImagesRestoreAndSaveWithoutExternalAccess()
    {
        string base64 = Png();
        using var input = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject Name='Logo' Width='75.6' Height='37.8' ImageIndex='0' ImageLocation='https://invalid.example/not-requested' SizeMode='Zoom' Grayscale='true' Transparency='0.25'/><PictureObject Name='Seal' ImageIndex='0'/></DataBand></ReportPage></pages><blobstore><item Stream='{base64}' Source='opaque-cache-key'/></blobstore></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(input);
        var picture = Assert.IsType<PictureLayoutContent>(report.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal("data:image/png;base64," + base64, picture.Source); Assert.True(picture.Grayscale); Assert.Equal(.25, picture.Transparency);
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.DoesNotContain("invalid.example", html);
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0;
        XDocument xml = XDocument.Load(saved); Assert.Single(xml.Root!.Element("blobstore")!.Elements());
        Assert.All(xml.Descendants("PictureObject"), element => { Assert.Equal("0", element.Attribute("ImageIndex")?.Value); Assert.Null(element.Attribute("Image")); }); saved.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(saved);
        Assert.Equal(html, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content));
    }

    /// <summary>最终图片及高级外观从真实准备结果重开，七格式消费且PNG字节不变。</summary>
    [Fact]
    public async Task PreparedPictureSaveReopenKeepsImageAndAppearance()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"Logo准备页\",\"pages\":[{\"name\":\"P\"}]}");
        report.Document.Pages[0].Bands.Add(new() { Name = "B", Kind = ReportBandKind.ReportTitle, Height = 40,
            Components = [new PictureObject { Name = "Logo", Source = "data:image/png;base64," + Png(), SourceKind = PictureSourceKind.Base64,
                Width = 30, Height = 20, SizeMode = PictureSizeMode.Cover, Shape = PictureShape.Ellipse, ImageAlign = PictureImageAlign.Bottom_Right,
                Angle = 30, Transparency = .123456789, Grayscale = true, Tile = true, Padding = new() { Left = 1, Top = 2, Right = 3, Bottom = 4 } }] });
        await report.PrepareAsync();
        byte[] png = (await report.RenderPreparedAsync(RenderFormat.Png)).Content;
        string html = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0;
        using Report loaded = new(); await loaded.LoadPreparedAsync(saved);
        Assert.Equal(html, Encoding.UTF8.GetString((await loaded.RenderPreparedAsync(RenderFormat.Html)).Content));
        Assert.Equal(png, (await loaded.RenderPreparedAsync(RenderFormat.Png)).Content);
        foreach (var format in new[] { RenderFormat.Pdf, RenderFormat.Svg, RenderFormat.Xlsx, RenderFormat.Docx, RenderFormat.Csv })
            Assert.NotEmpty((await loaded.RenderPreparedAsync(format)).Content);
        var content = Assert.IsType<PictureLayoutContent>(loaded.PreparedPages!.Pages[0].Bands[0].Components[0].Content);
        Assert.Equal(PictureSourceKind.Base64, content.SourceKind); Assert.Equal(.123456789, content.Transparency);
    }

    /// <summary>内联原生图片不依赖资源表，也不按路径加载。</summary>
    [Fact]
    public async Task NativeInlineImageRestores()
    {
        string image = Png(); using var input = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject Image='{image}'/></DataBand></ReportPage></pages></preparedreport>");
        var result = await new FpxPreparedLayoutReader().ReadAsync(input);
        Assert.Equal("data:image/png;base64," + image, Assert.IsType<PictureLayoutContent>(result.Layout.Pages[0].Bands[0].Components[0].Content).Source);
        Assert.Equal(PictureSizeMode.Contain, Assert.IsType<PictureLayoutContent>(result.Layout.Pages[0].Bands[0].Components[0].Content).SizeMode);
    }

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    /// <summary>显式坏外观和缺失嵌入内容必须拒绝；原数据来源不得成为导出时的文件或网络读取入口。</summary>
    [Theory]
    [InlineData("ImageIndex='-2'")]
    [InlineData("ImageIndex='99'")]
    [InlineData("ImageIndex='invalid'")]
    [InlineData("Image='not-base64'")]
    [InlineData("ImageIndex='0' Image='AAAA'")]
    [InlineData("ImageLocation='https://invalid.example/no-request'")]
    [InlineData("ImageLocation='C:/not-readable/secret.png'")]
    [InlineData("ImageIndex='0' Shape='Unknown'")]
    [InlineData("ImageIndex='0' ImageAlign='999'")]
    [InlineData("ImageIndex='0' SizeMode='CenterImage'")]
    [InlineData("ImageIndex='0' Transparency='1.1'")]
    [InlineData("ImageIndex='0' Angle='30.5'")]
    [InlineData("ImageIndex='0' Grayscale='maybe'")]
    [InlineData("ImageIndex='0' Padding='-1,0,0,0'")]
    [InlineData("ImageIndex='0' Padding='1000,0,0,0'")]
    [InlineData("ImageIndex='0' Border.Style='Dash'")]
    [InlineData("ImageIndex='0' ArtsReport.PictureSourceKind='999'")]
    public async Task BadPicturesPreserveSourceDiagnostics(string attributes)
    {
        using var input = Input($"<preparedreport>\n<pages><ReportPage><DataBand>\n<PictureObject Name='BadLogo' Width='75.6' Height='37.8' {attributes}/></DataBand></ReportPage></pages><blobstore><item Stream='{Png()}'/></blobstore></preparedreport>");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input));
        Assert.Equal("BadLogo", error.Data["FpxObjectName"]); Assert.True(Convert.ToInt32(error.Data["FpxLineNumber"]) >= 3);
    }

    /// <summary>没有图像内容的静态空对象不凭空套占位；最终尺寸不被源MaxWidth再次收缩。</summary>
    [Fact]
    public async Task EmptyImageAndFrozenMaximumSizeRestore()
    {
        using var input = Input("<preparedreport><pages><ReportPage><DataBand><PictureObject Width='75.6' Height='37.8' MaxWidth='3.78' ImageIndex='-1' SizeMode='AutoSize'/></DataBand></ReportPage></pages></preparedreport>");
        var result = await new FpxPreparedLayoutReader().ReadAsync(input);
        var component = result.Layout.Pages[0].Bands[0].Components[0];
        Assert.Equal(20, component.Bounds.Width, 8); Assert.Equal("", Assert.IsType<PictureLayoutContent>(component.Content).Source);
        Assert.Equal(PictureSizeMode.Normal, Assert.IsType<PictureLayoutContent>(component.Content).SizeMode);
    }

    /// <summary>未引用的资源仍保留有损保存门禁，不能仅因某张图已映射就丢弃其他资源。</summary>
    [Fact]
    public async Task UnconsumedResourcesStillBlockSaving()
    {
        using var input = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject ImageIndex='0'/></DataBand></ReportPage></pages><blobstore><item Stream='{Png()}'/><item Payload='unknown'/></blobstore></preparedreport>");
        using Report report = new(); await report.LoadPreparedAsync(input);
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output)); Assert.Equal(new byte[] { 42 }, output.ToArray());
    }

    /// <summary>损坏资源表、坏编码与图片尺寸超限不能变成成功的空占位。</summary>
    [Fact]
    public async Task RejectsMalformedResourcesAndOversizedRaster()
    {
        foreach (string resource in new[] { "<item Stream='bad'/>", "<item/>", "<item Stream='AAAA' Extra='unknown'/>", "<item Stream='AAAA'><Child/></item>" })
        {
            using var input = Input("<preparedreport><pages><ReportPage><DataBand><PictureObject ImageIndex='0'/></DataBand></ReportPage></pages><blobstore>" + resource + "</blobstore></preparedreport>");
            await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input));
        }
        using SKBitmap bitmap = new(8193, 1); bitmap.Erase(SKColors.Red); using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var huge = Input("<preparedreport><pages><ReportPage><DataBand><PictureObject Image='" + Convert.ToBase64String(data.ToArray()) + "'/></DataBand></ReportPage></pages></preparedreport>");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(huge));
        byte[] truncated = Convert.FromBase64String(Png());
        Assert.Throws<InvalidDataException>(() => ArtsReport.Imaging.PictureRasterValidator.Validate(truncated.AsSpan(0, truncated.Length / 2)));
        Assert.Throws<InvalidDataException>(() => ArtsReport.Imaging.PictureRasterValidator.Validate(new byte[8 * 1024 * 1024 + 1]));
    }

    /// <summary>保存不访问晚绑定来源，失败不触及输出字节；Data URL的MIME必须与实际编码一致。</summary>
    [Theory]
    [InlineData("path")]
    [InlineData("mime")]
    public async Task SaveDoesNotResolveExternalImages(string kind)
    {
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = [new()
            { ComponentKind = nameof(PictureObject), Content = new PictureLayoutContent { Source = kind == "path" ? "C:/not-readable/secret.png" : "data:image/jpeg;base64," + Png() } }] }] }] };
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(output, layout, "bad"));
        Assert.Equal(new byte[] { 42 }, output.ToArray()); Assert.True(output.CanWrite);
    }

    /// <summary>图片别名差量使用最终ImageIndex，资源共享字符串不重复解码；源路径与表达式不参与恢复。</summary>
    [Fact]
    public async Task AliasedPictureResourcesShareFinalBytes()
    {
        using var input = Input($"""
            <preparedreport><pages><p><b><i ImageIndex="0"/><i ImageIndex="0" Visible="false"/></b></p></pages>
            <sourcepages><ReportPage Name="Page"><DataBand Name="Rows"><PictureObject Name="Logo" Width="75.6" Height="37.8" ImageLocation="C:/not-readable/secret.png" DataColumn="[NotQueried]" ImageSourceExpression="throw"/></DataBand></ReportPage></sourcepages>
            <dictionary><p name="Page0"/><b name="Page0.Rows"/><i name="Page0.Logo"/></dictionary>
            <blobstore><item Stream="{Png()}"/></blobstore></preparedreport>
            """);
        var result = await new FpxPreparedLayoutReader().ReadAsync(input);
        var items = result.Layout.Pages[0].Bands[0].Components;
        var first = Assert.IsType<PictureLayoutContent>(items[0].Content); var second = Assert.IsType<PictureLayoutContent>(items[1].Content);
        Assert.Same(first.Source, second.Source); Assert.True(items[0].IsVisible); Assert.False(items[1].IsVisible); Assert.True(result.PictureResourcesMapped);
    }

    /// <summary>重复资源分区不能让索引指向猜测合并后的内容，坏加载不改变旧缓存。</summary>
    [Fact]
    public async Task DuplicateResourceSectionsFailWithoutReplacingCache()
    {
        using Report report = new(); using var good = Input("<preparedreport><pages/></preparedreport>"); await report.LoadPreparedAsync(good);
        var old = report.PreparedPages;
        using var bad = Input($"<preparedreport><pages><ReportPage><DataBand><PictureObject ImageIndex='0'/></DataBand></ReportPage></pages><blobstore><item Stream='{Png()}'/></blobstore><blobstore/></preparedreport>");
        await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(bad)); Assert.Same(old, report.PreparedPages);
    }

    /// <summary>单图合法但资源总量过大仍拒绝，写出与读取共享16MiB预算；流未被部分写入。</summary>
    [Fact]
    public async Task AggregateResourceBudgetAppliesToWriterAndReader()
    {
        // 自编24bpp BMP：2048×512=3MiB像素，六份不同末像素总量超过16MiB，各图均在单图/尺寸预算内。
        byte[] bmp = new byte[54 + 2048 * 512 * 3]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        void Int(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(offset, 4), value);
        Int(2, bmp.Length); Int(10, 54); Int(14, 40); Int(18, 2048); Int(22, 512); bmp[26] = 1; bmp[28] = 24; Int(34, bmp.Length - 54);
        List<LayoutComponent> pictures = []; List<string> resources = [];
        for (int index = 0; index < 6; index++)
        {
            bmp[^1] = (byte)index; string base64 = Convert.ToBase64String(bmp); resources.Add("<item Stream='" + base64 + "'/>");
            pictures.Add(new() { ComponentKind = nameof(PictureObject), Content = new PictureLayoutContent { Source = "data:image/bmp;base64," + base64 } });
        }
        ReportLayoutDocument layout = new() { Pages = [new() { Width = 210, Height = 297, Bands = [new() { Components = pictures }] }] };
        using MemoryStream output = new(); output.WriteByte(42);
        var write = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(output, layout, "bounded"));
        Assert.Contains("16MiB", write.Message); Assert.Equal(new byte[] { 42 }, output.ToArray());
        using var input = Input("<preparedreport><pages><ReportPage><DataBand>" + string.Concat(Enumerable.Range(0, 6).Select(index => $"<PictureObject ImageIndex='{index}'/>")) +
            "</DataBand></ReportPage></pages><blobstore>" + string.Concat(resources) + "</blobstore></preparedreport>");
        var read = await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(input)); Assert.Contains("16MiB", read.Message);
    }
}

using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>原生FPX结构的属性差量、来源身份与有界读取回归；夹具按公开协议编写，未冒充商业版运行差分。</summary>
public sealed class FpxPreparedXmlReaderTests
{
    private const string Minimal = "<preparedreport><pages><ReportPage/></pages></preparedreport>";

    /// <summary>展开类型与属性，显式空值覆盖源值；运行子对象独立，不把源模板的明细重复导入。</summary>
    [Fact]
    public async Task AliasesInheritOnlyAttributesAndPreserveRuntimeOrder()
    {
        using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "prepared-structure.fpx"));
        FpxPreparedXmlDocument document = await new FpxPreparedXmlReader().ReadAsync(input);
        Assert.Equal("FPX脱敏结构夹具", document.Title); Assert.True(input.CanRead);
        Assert.Equal(2, document.Pages.Count);
        FpxPreparedXmlNode first = document.Pages[0], second = document.Pages[1];
        Assert.Equal("ReportPage", first.TypeName); Assert.Equal("210", first.Attributes["PaperHeight"]);
        Assert.Equal("297", second.Attributes["PaperHeight"]); Assert.Equal("210", first.Attributes["PaperWidth"]);
        var band = Assert.Single(first.Children); Assert.Equal("DataBand", band.TypeName); Assert.Equal("22", band.Attributes["Height"]);
        Assert.Equal(2, band.Children.Count);
        Assert.All(band.Children, node => { Assert.Equal("TextObject", node.TypeName); Assert.Equal("Amount", node.Attributes["Name"]); Assert.Empty(node.Children); });
        Assert.Equal("已计算金额37.5", band.Children[0].Attributes["Text"]); Assert.Equal("", band.Children[1].Attributes["Text"]);
        Assert.Equal("Arial, 10pt", band.Children[1].Attributes["Font"]);
        Assert.NotSame(band.Children[0], band.Children[1]); Assert.NotSame(band.Children[0].Attributes, band.Children[1].Attributes);
        Assert.Same(band.Children[0].SourcePrototype, band.Children[1].SourcePrototype);
        Assert.Equal("第二页固定内容", Assert.Single(Assert.Single(second.Children).Children).Attributes["Text"]);
        Assert.Equal("AAECAw==", document.SourceXml.Root!.Element("blobstore")!.Element("item")!.Attribute("Payload")!.Value);
        Assert.NotNull(document.SourceXml.Root.Element("bookmarks")); Assert.NotNull(document.SourceXml.Root.Element("outline"));
    }

    /// <summary>源页按零起始索引定位，不按页面显示名称；同名组件在不同源页属于独立命名域。</summary>
    [Fact]
    public async Task SourceIndexUsesPageNumberAndScopedObjectNames()
    {
        const string xml = """
            <preparedreport><pages><p2><t2/></p2><p1><t1/></p1></pages><sourcepages>
            <ReportPage Name="Same"><TextObject Name="Shared" Text="first"/></ReportPage>
            <ReportPage Name="Same"><TextObject Name="Shared" Text="second"/></ReportPage>
            </sourcepages><dictionary><p1 name="Page0"/><p2 name="Page1"/><t1 name="Page0.Shared"/><t2 name="Page1.Shared"/></dictionary></preparedreport>
            """;
        var result = await ReadAsync(xml);
        Assert.Equal("second", Assert.Single(result.Pages[0].Children).Attributes["Text"]);
        Assert.Equal("first", Assert.Single(result.Pages[1].Children).Attributes["Text"]);
    }

    /// <summary>直接类型、方括号正文和未知属性仅作为结构保留，不计算表达式或加载外部图片。</summary>
    [Fact]
    public async Task ConcreteObjectsKeepLiteralDataAndOpaqueProperties()
    {
        var document = await ReadAsync("""
            <preparedreport><pages><ReportPage><DataBand><TextObject Text="[Parameters.Secret]" Plugin.Value="literal"><![CDATA[[not evaluated]]]></TextObject></DataBand></ReportPage></pages>
            <blobstore><item Source="https://invalid.example/do-not-fetch"/></blobstore></preparedreport>
            """);
        var text = Assert.Single(Assert.Single(Assert.Single(document.Pages).Children).Children);
        Assert.Null(text.SourcePrototype); Assert.Equal("[Parameters.Secret]", text.Attributes["Text"]);
        Assert.Equal("[not evaluated]", text.Text); Assert.Equal("literal", text.Attributes["Plugin.Value"]);
        Assert.Contains("do-not-fetch", document.SourceXml.ToString());
    }

    /// <summary>结构、来源、名称空间或DTD无效时明确拒绝，不能静默降级成空报表或猜测别名。</summary>
    [Theory]
    [InlineData("<Report><pages/></Report>")]
    [InlineData("<preparedreport/>")]
    [InlineData("<preparedreport><pages/><pages/></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages/><sourcepages/></preparedreport>")]
    [InlineData("<preparedreport><pages/><dictionary/><dictionary/></preparedreport>")]
    [InlineData("<preparedreport><pages>not an object</pages></preparedreport>")]
    [InlineData("<preparedreport><pages><DataBand/></pages></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><DataBand/></sourcepages></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><ReportPage><TextObject Name='A'/><TextObject Name='A'/></ReportPage></sourcepages></preparedreport>")]
    [InlineData("<preparedreport><pages/><dictionary><t1 name='Page0.Missing'/></dictionary></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><ReportPage/></sourcepages><dictionary><p1 name='page0'/></dictionary></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><ReportPage/></sourcepages><dictionary><p1 name='Page0'/><p1 name='Page0'/></dictionary></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><ReportPage/></sourcepages><dictionary><p1 Name='Page0'/></dictionary></preparedreport>")]
    [InlineData("<preparedreport><pages/><sourcepages><ReportPage/></sourcepages><dictionary><p1 name='Page0'>unexpected</p1></dictionary></preparedreport>")]
    [InlineData("<preparedreport xmlns='urn:unexpected'><pages/></preparedreport>")]
    [InlineData("<preparedreport xmlns:p='urn:unexpected'><pages/></preparedreport>")]
    [InlineData("<!DOCTYPE preparedreport [<!ENTITY x SYSTEM 'file:///must-not-read'>]><preparedreport><pages/>&x;</preparedreport>")]
    [InlineData("<preparedreport><pages></preparedreport>")]
    [InlineData("<preparedreport><pages/></preparedreport>trailing")]
    public async Task InvalidProtocolIsRejected(string xml)
        => await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(xml));

    /// <summary>源类型与别名冲突时不递归猜测，避免循环/多次展开产生不同组件。</summary>
    [Fact]
    public async Task AliasTypeShadowingIsRejected()
    {
        const string xml = "<preparedreport><pages><p1><t1/></p1></pages><sourcepages><ReportPage><t1 Name='A'/></ReportPage></sourcepages><dictionary><p1 name='Page0'/><t1 name='Page0.A'/></dictionary></preparedreport>";
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(xml));
        Assert.Contains("类型与别名冲突", error.Message);
    }

    /// <summary>流从当前位置读取且无须Length/Position/Seek；接口不关闭输入或读取流外尾部之前的前缀。</summary>
    [Fact]
    public async Task NonSeekableInputAndCurrentPositionAreSupported()
    {
        using ProbeStream nonSeekable = new(Encoding.UTF8.GetBytes(Minimal));
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(nonSeekable)).Pages);
        Assert.False(nonSeekable.WasDisposed);
        using MemoryStream seekable = new(Encoding.UTF8.GetBytes("prefix" + Minimal)); seekable.Position = 6;
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(seekable)).Pages);
        Assert.True(seekable.CanRead); Assert.Equal(seekable.Length, seekable.Position);
    }

    /// <summary>精确字节上限可通过，再少一字节必须拒绝；深度/节点在创建DOM时受限。</summary>
    [Fact]
    public async Task InputLimitsIncludeBoundaryAndTreeAllocation()
    {
        int bytes = Encoding.UTF8.GetByteCount(Minimal);
        Assert.Single((await ReadAsync(Minimal, new() { MaximumBytes = bytes, MaximumDepth = 3, MaximumNodes = 3 })).Pages);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(Minimal, new() { MaximumBytes = bytes - 1 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(Minimal, new() { MaximumDepth = 2 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(Minimal, new() { MaximumNodes = 2 }));
        string deep = "<preparedreport><pages><ReportPage>" + string.Concat(Enumerable.Repeat("<ContainerObject>", 70)) +
            string.Concat(Enumerable.Repeat("</ContainerObject>", 70)) + "</ReportPage></pages></preparedreport>";
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(deep));
    }

    /// <summary>很小的输入也可能因重复源属性放大；展开字符配额独立于输入字节限制。</summary>
    [Fact]
    public async Task AttributeAmplificationHasAnIndependentLimit()
    {
        string xml = "<preparedreport><pages><p1>" + string.Concat(Enumerable.Repeat("<t1/>", 30)) +
            "</p1></pages><sourcepages><ReportPage><TextObject Name='A' Text='" + new string('x', 1000) +
            "'/></ReportPage></sourcepages><dictionary><p1 name='Page0'/><t1 name='Page0.A'/></dictionary></preparedreport>";
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(xml, new() { MaximumExpandedCharacters = 5000 }));
        Assert.Contains("展开后的字符", error.Message);
        Assert.Equal(30, Assert.Single((await ReadAsync(xml, new() { MaximumExpandedCharacters = 100000 })).Pages).Children.Count);
    }

    /// <summary>限额非法时不读取；已经开始的操作使用初始限额，不被调用方后续修改放宽或缩紧。</summary>
    [Fact]
    public async Task OptionsAreValidatedAndSnapshotted()
    {
        foreach (FpxReadOptions options in new[] { new FpxReadOptions { MaximumBytes = 0 }, new() { MaximumDepth = 257 }, new() { MaximumNodes = 0 }, new() { MaximumExpandedCharacters = -1 } })
        {
            using ProbeStream input = new(Encoding.UTF8.GetBytes(Minimal));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new FpxPreparedXmlReader().ReadAsync(input, options));
            Assert.Equal(0, input.ReadCount);
        }
        FpxReadOptions changing = new();
        using ProbeStream source = new(Encoding.UTF8.GetBytes(Minimal), () => { changing.MaximumBytes = 1; changing.MaximumDepth = 1; changing.MaximumNodes = 1; changing.MaximumExpandedCharacters = 1; });
        Assert.Single((await new FpxPreparedXmlReader().ReadAsync(source, changing)).Pages);
    }

    /// <summary>预取消/读取时取消直接传播，不关闭宿主流或发布半份结构。</summary>
    [Fact]
    public async Task CancellationDoesNotOwnTheInputStream()
    {
        using CancellationTokenSource cancelled = new(); cancelled.Cancel();
        using ProbeStream before = new(Encoding.UTF8.GetBytes(Minimal));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FpxPreparedXmlReader().ReadAsync(before, cancellationToken: cancelled.Token));
        Assert.Equal(0, before.ReadCount); Assert.False(before.WasDisposed);
        using CancellationTokenSource during = new();
        using ProbeStream input = new(Encoding.UTF8.GetBytes(Minimal), during.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FpxPreparedXmlReader().ReadAsync(input, cancellationToken: during.Token));
        Assert.False(input.WasDisposed);
    }

    /// <summary>明确拒绝坏压缩头、任意二进制或空流；合法Gzip承载另有正式加载回归。</summary>
    [Fact]
    public async Task UnsupportedBinaryAndEmptyPayloadsAreRejected()
    {
        using MemoryStream compressed = new();
        using (GZipStream gzip = new(compressed, CompressionLevel.Optimal, true)) await gzip.WriteAsync(Encoding.UTF8.GetBytes(Minimal));
        compressed.GetBuffer()[2] = 0;
        compressed.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(compressed));
        using MemoryStream empty = new(); await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedXmlReader().ReadAsync(empty));
    }

    /// <summary>语义错误必须保留实际别名对象和输入行列，不能只报告一个无来源的“格式错误”。</summary>
    [Fact]
    public async Task BrokenAliasRetainsSourceLocation()
    {
        const string xml = """
            <preparedreport>
              <pages/>
              <dictionary>
                <bad name="Page0.Missing"/>
              </dictionary>
            </preparedreport>
            """;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(xml));
        Assert.Equal(4, error.Data["FpxLineNumber"]);
        Assert.Equal("bad", error.Data["FpxObjectName"]);
        Assert.True(Assert.IsType<int>(error.Data["FpxLinePosition"]) > 0);
    }

    /// <summary>底层XML解析异常作为原始原因保留，且提供结构化行列供接入宿主做安全诊断。</summary>
    [Fact]
    public async Task XmlErrorRetainsCauseAndLocation()
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync("<preparedreport>\n<pages></preparedreport>"));
        Assert.IsType<System.Xml.XmlException>(error.InnerException);
        Assert.Equal(2, error.Data["FpxLineNumber"]);
    }

    private static async Task<FpxPreparedXmlDocument> ReadAsync(string xml, FpxReadOptions? options = null)
    { using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); return await new FpxPreparedXmlReader().ReadAsync(input, options); }

    private sealed class ProbeStream(byte[] content, Action? firstRead = null) : Stream
    {
        private readonly MemoryStream _inner = new(content);
        internal bool WasDisposed { get; private set; }
        internal int ReadCount { get; private set; }
        public override bool CanRead => !WasDisposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new InvalidOperationException("不得读取不可定位流Length。");
        public override long Position { get => throw new InvalidOperationException("不得读取不可定位流Position。"); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { if (ReadCount++ == 0) firstRead?.Invoke(); return _inner.ReadAsync(buffer, cancellationToken); }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { WasDisposed = true; if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
}

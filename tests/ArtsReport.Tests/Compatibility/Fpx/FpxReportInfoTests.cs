using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Printing.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Compatibility.Fpx;

/// <summary>准备文件信息与当前模板隔离，验证已知字段保存而未知根元数据仍拒绝；无窗口或设备。</summary>
public sealed class FpxReportInfoTests
{
    /// <summary>真实原生属性子集跨未压缩/Gzip保存保持原值，不把日期按当前文化重写，不改变模板与脚本授权。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KnownNativeInfoSurvivesSave(bool compress)
    {
        const string xml = """<preparedreport ReportInfo.Name="原批标题" ReportInfo.Author="作者&amp;&lt;甲&gt;" ReportInfo.Description="" ReportInfo.Created="30.10.2026 08:01:02" ReportInfo.Modified="opaque-date" ReportInfo.CreatorVersion="2027.1.0" ReportInfo.Keywords="登记,凭证" ReportInfo.Creator="可信宿主"><pages/></preparedreport>""";
        using Report report = await Report.FromStringAsync("{\"name\":\"不被替换的模板\"}");
        report.AllowScriptExecution = true; object document = report.Document;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml)); await report.LoadPreparedAsync(input);
        using MemoryStream output = new();
        // 只通过正式保存/加载入口核对原属性，不绕过未知元数据拒绝规则。
        await report.SavePreparedAsync(output, new() { Compress = compress }, default);
        output.Position = 0;
        using Report reopened = new(); await reopened.LoadPreparedAsync(output);
        using MemoryStream plain = new(); await reopened.SavePreparedAsync(plain); plain.Position = 0;
        XElement actual = XDocument.Load(plain).Root!;
        foreach (XAttribute attribute in XDocument.Parse(xml).Root!.Attributes()) Assert.Equal(attribute.Value, actual.Attribute(attribute.Name)?.Value);
        Assert.Same(document, report.Document); Assert.Equal("不被替换的模板", report.Document.Name); Assert.True(report.AllowScriptExecution);
    }

    /// <summary>普通Prepare冻结完整信息；当前模板修改不污染已准备文件，追加保留首批信息，非追加换成新批。</summary>
    [Fact]
    public async Task PreparedInfoIsFrozenAndAppendKeepsFirstBatch()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"批次A\",\"author\":\"作者A\",\"description\":\"说明A\",\"keywords\":\"标签A\",\"creator\":\"宿主A\",\"pages\":[{}]}");
        await report.PrepareAsync();
        report.Document.Name = "批次B"; report.Document.Author = "作者B"; report.Document.Description = "说明B";
        report.Document.Keywords = "标签B"; report.Document.Creator = "宿主B";
        await AssertInfoAsync(report, "A");
        await report.PrepareAsync(true); await AssertInfoAsync(report, "A");
        await report.PrepareAsync(false); await AssertInfoAsync(report, "B");
    }

    /// <summary>未知ReportInfo属性不能被通配前缀误认为已支持；失败不能写流，也不能替换旧准备状态。</summary>
    [Fact]
    public async Task UnknownInfoStillRejectsLossySave()
    {
        using Report report = new(); using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport ReportInfo.FutureExtension='keep'><pages/></preparedreport>"));
        await report.LoadPreparedAsync(input); object snapshot = report.PreparedPages!;
        using MemoryStream output = new(); output.WriteByte(42);
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SavePreparedAsync(output, new() { Compress = true }, default));
        Assert.Equal(new byte[] { 42 }, output.ToArray()); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>普通渲染/准备导出及原生FPX导出都传递同批PDF信息，不把当前模板或生成器版本当作原创建应用。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PdfUsesSameBatchInfo(bool native)
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"FrozenTitle\",\"author\":\"FrozenAuthor\",\"description\":\"FrozenSubject\",\"keywords\":\"FrozenKeywords\",\"creator\":\"FrozenCreator\",\"pages\":[{}]}");
        if (native)
        {
            using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport ReportInfo.Name='FrozenTitle' ReportInfo.Author='FrozenAuthor' ReportInfo.Description='FrozenSubject' ReportInfo.Keywords='FrozenKeywords' ReportInfo.Creator='FrozenCreator' ReportInfo.CreatorVersion='NeverUseAsCreator'><pages><ReportPage><DataBand/></ReportPage></pages></preparedreport>"));
            await report.LoadPreparedAsync(input);
        }
        else
        {
            string ordinary = Encoding.Latin1.GetString((await report.RenderAsync(RenderFormat.Pdf)).Content);
            Assert.Contains("FrozenAuthor", ordinary);
        }
        report.Document.Author = "CurrentAuthor"; report.Document.Creator = "CurrentCreator";
        string pdf = Encoding.Latin1.GetString((await report.RenderPreparedAsync(RenderFormat.Pdf)).Content);
        foreach (string value in new[] { "FrozenTitle", "FrozenAuthor", "FrozenSubject", "FrozenKeywords", "FrozenCreator" }) Assert.Contains(value, pdf);
        Assert.DoesNotContain("CurrentAuthor", pdf); Assert.DoesNotContain("CurrentCreator", pdf); Assert.DoesNotContain("NeverUseAsCreator", pdf);
    }

    /// <summary>追加保留首批原生日期/版本，失败加载保留原快照，Prepare失败/Clear/Dispose按原生命周期撤销信息。</summary>
    [Fact]
    public async Task NativeInfoRespectsLifecycleAndFailureBoundaries()
    {
        using Report report = new();
        Assert.Null(report.PreparedReportInfo);
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport ReportInfo.Name='Native' ReportInfo.Author='A' ReportInfo.Created='raw-date' ReportInfo.CreatorVersion='raw-version'><pages/></preparedreport>"));
        await report.LoadPreparedAsync(input); FpxReportInfo first = report.PreparedReportInfo!;
        using MemoryStream invalid = new(Encoding.UTF8.GetBytes("<preparedreport><pages/>"));
        await Assert.ThrowsAsync<InvalidDataException>(() => report.LoadPreparedAsync(invalid)); Assert.Same(first, report.PreparedReportInfo);
        await report.LoadFromStringAsync("{\"name\":\"NewTemplate\",\"author\":\"B\",\"pages\":[{}]}");
        await report.PrepareAsync(true); Assert.Same(first, report.PreparedReportInfo);
        Assert.Equal("raw-date", report.PreparedReportInfo!.Created); Assert.Equal("raw-version", report.PreparedReportInfo.CreatorVersion);
        report.StartReport += (_, _) => throw new InvalidOperationException("模拟本批准备失败");
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.PrepareAsync()); Assert.False(report.IsPrepared); Assert.Null(report.PreparedReportInfo);
        report.Clear(); Assert.Null(report.PreparedReportInfo); report.Dispose();
        Assert.Throws<ObjectDisposedException>(() => report.PreparedReportInfo); Assert.Equal("A", first.Author);
    }

    /// <summary>已知字段快照不能被低层可编辑SourceXml反向污染，显式空和未声明仍区分。</summary>
    [Fact]
    public async Task ReadInfoIsImmutableSnapshotOfSource()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport ReportInfo.Author='' ReportInfo.Created='unparsed'><pages/></preparedreport>"));
        var loaded = await new FpxPreparedLayoutReader().ReadAsync(input);
        loaded.Source.SourceXml.Root!.SetAttributeValue("ReportInfo.Author", "modified source");
        Assert.Equal("", loaded.ReportInfo.Author); Assert.Null(loaded.ReportInfo.Description); Assert.Equal("unparsed", loaded.ReportInfo.Created);
        var edited = loaded.ReportInfo with { Author = "new snapshot" };
        Assert.Equal("new snapshot", edited.Author); Assert.Equal("", loaded.ReportInfo.Author);
    }

    /// <summary>外部准备布局的单页PNG依旧不要求当前Report加载模板，元数据补齐不能收窄原入口。</summary>
    [Fact]
    public async Task ExternalPageRenderingStillNeedsNoTemplate()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport><pages><ReportPage/></pages></preparedreport>"));
        var layout = (await new FpxPreparedLayoutReader().ReadAsync(input)).Layout;
        using Report report = new();
        Assert.NotEmpty(await report.RenderPageAsync(layout, 0));
    }

    /// <summary>正式PrintPrepared只向测试替身提交同批PDF信息，完全不枚举或提交真实设备。</summary>
    [Fact]
    public async Task PrintPreparedKeepsNativeInfoInSubmittedPdf()
    {
        InspectingPrintService printing = new(); using Report report = new(printing: printing);
        using MemoryStream input = new(Encoding.UTF8.GetBytes("<preparedreport ReportInfo.Name='FrozenJob' ReportInfo.Author='FrozenAuthor'><pages><ReportPage/></pages></preparedreport>"));
        await report.LoadPreparedAsync(input); await report.LoadFromStringAsync("{\"name\":\"CurrentJob\",\"author\":\"CurrentAuthor\"}");
        Assert.True((await report.PrintPreparedAsync()).Success); Assert.Equal(1, printing.Calls);
        Assert.Equal("FrozenJob", printing.Name); Assert.Contains("FrozenAuthor", printing.Pdf); Assert.DoesNotContain("CurrentAuthor", printing.Pdf);
    }

    /// <summary>普通打印也只准备/提交一次，Finish事件改变模板不能让PDF与作业名属于不同批次。</summary>
    [Fact]
    public async Task OrdinaryPrintDelegatesOnePreparedBatch()
    {
        InspectingPrintService printing = new(); using Report report = new(printing: printing);
        await report.LoadFromStringAsync("{\"name\":\"FrozenJob\",\"author\":\"FrozenAuthor\",\"pages\":[{}]}");
        int starts = 0; report.StartReport += (_, _) => starts++;
        report.FinishReport += (_, _) => { report.Document.Name = "ChangedJob"; report.Document.Author = "ChangedAuthor"; };
        Assert.True((await report.PrintAsync()).Success); Assert.Equal(1, starts); Assert.Equal(1, printing.Calls);
        Assert.Equal("FrozenJob", printing.Name); Assert.Contains("FrozenAuthor", printing.Pdf); Assert.DoesNotContain("ChangedAuthor", printing.Pdf);
    }

    private sealed class InspectingPrintService : IPrintService
    {
        internal int Calls { get; private set; }
        internal string Name { get; private set; } = "";
        internal string Pdf { get; private set; } = "";
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("离线元数据回归禁止查询设备。");
        public async Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
        {
            Calls++; Name = job.Name; Pdf = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(job.FilePath, cancellationToken));
            return new(true, "仅离线测试替身受理，不代表设备打印");
        }
    }

    private static async Task AssertInfoAsync(Report report, string batch)
    {
        using MemoryStream saved = new(); await report.SavePreparedAsync(saved); saved.Position = 0;
        XElement root = XDocument.Load(saved).Root!;
        Assert.Equal("批次" + batch, root.Attribute("ReportInfo.Name")?.Value);
        Assert.Equal("作者" + batch, root.Attribute("ReportInfo.Author")?.Value);
        Assert.Equal("说明" + batch, root.Attribute("ReportInfo.Description")?.Value);
        Assert.Equal("标签" + batch, root.Attribute("ReportInfo.Keywords")?.Value);
        Assert.Equal("宿主" + batch, root.Attribute("ReportInfo.Creator")?.Value);
    }
}

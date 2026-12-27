using System.Text;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using Voucher = ArtsReport.Tests.Compatibility.Frx.FrxBusinessObjectConversionTests.Voucher;

namespace ArtsReport.Tests.Integration;

/// <summary>真实文件迁移入口复用唯一解析/注册管线，验证选项、取消、失败保旧及文件句柄释放。</summary>
public sealed class ReportFileLoadOptionsTests
{
    /// <summary>文件FRX直接迁移，空第二单不复用明细；三格式产品文件再打开仍保留宿主绑定和冻结结果。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task FileMigrationAndProductFileRoundTripKeepBindings(string format)
    {
        string native = (await NativeAsync()).Replace("[Orders.显示明细.Label]", "[Orders.显示明细.Label] / [Orders.Name]", StringComparison.Ordinal);
        string path = await FixtureAsync(native, "frx");
        using Report report = new();
        ReportLoadOptions options = StrictMigration();
        await report.LoadAsync(path, options);
        Assert.Empty(options.Diagnostics); Assert.True(options.ConvertBusinessObjectHierarchy); Assert.True(options.RejectUnsupportedContent);
        Voucher first = new() { Name = "合成0012", Lines = [new() { Label = "甲明细" }] }, second = new() { Name = "合成0013" };
        report.RegisterData(new[] { first, second }, "Orders", 1);
        Assert.Equal(0, first.Reads); Assert.Equal(0, second.Reads);
        string[] expected = ["合成0012", "甲明细 / 合成0012", "合成0013"];
        Assert.Equal(expected, Values(await report.PrepareAsync()));
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        string product = await FixtureAsync(await report.SaveToStringAsync("product." + format), format);
        await report.LoadAsync(product, new ReportLoadOptions { RejectUnsupportedContent = true });
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);
        Assert.Equal(expected, Values(await report.PrepareAsync()));
        Assert.Equal(2, first.Reads); Assert.Equal(2, second.Reads);
        Exclusive(path); Exclusive(product);
    }

    /// <summary>缺失、占用、损坏和已知不支持内容都保留可用文档及准备结果，失败不占有文件句柄。</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("locked")]
    [InlineData("invalid")]
    [InlineData("script")]
    public async Task FailedFileLoadPreservesDocumentAndPreparedSnapshot(string kind)
    {
        string source = await NativeAsync();
        if (kind == "invalid") source = "<Report>";
        if (kind == "script") source = source.Replace("<Dictionary>", "<ScriptText>private int N;</ScriptText><Dictionary>", StringComparison.Ordinal);
        string path = await FixtureAsync(source, "frx");
        using Report report = await Report.FromStringAsync("""{"pages":[{"bands":[{"kind":"ReportTitle","height":8,"components":[{"$type":"text","width":60,"height":6,"text":"旧快照"}]}]}]}""");
        await report.PrepareAsync();
        var document = report.Document; var prepared = report.PreparedPages;
        byte[] frozen = (await report.RenderPreparedAsync(RenderFormat.Csv)).Content;
        ReportLoadOptions options = StrictMigration();
        using FileStream? locked = kind == "locked" ? File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
        if (kind == "missing") await Assert.ThrowsAsync<FileNotFoundException>(() => report.LoadAsync(path + ".missing", options));
        else if (kind == "locked") await Assert.ThrowsAnyAsync<IOException>(() => report.LoadAsync(path, options));
        else
        {
            var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadAsync(path, options));
            if (kind == "script")
            {
                Assert.Contains("FRX_BUSINESS_OBJECT_CONVERSION_UNSUPPORTED", error.Message);
                Assert.Single(options.Diagnostics);
            }
        }
        Assert.Same(document, report.Document); Assert.Same(prepared, report.PreparedPages);
        Assert.Equal(frozen, (await report.RenderPreparedAsync(RenderFormat.Csv)).Content);
        locked?.Dispose(); Exclusive(path);
    }

    /// <summary>预取消优先于打开不存在的路径，不创建目录，不替换当前文档。</summary>
    [Fact]
    public async Task PreCanceledFileLoadDoesNotOpenMissingPath()
    {
        using Report report = await Report.FromStringAsync("""{"pages":[]}""");
        var document = report.Document;
        string directory = Path.Combine(Path.GetTempPath(), "ArtsReport.FileLoad-Never-" + Guid.NewGuid().ToString("N"));
        using CancellationTokenSource cancellation = new(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadAsync(Path.Combine(directory, "missing.frx"), StrictMigration(), cancellation.Token));
        Assert.False(Directory.Exists(directory)); Assert.Same(document, report.Document);
    }

    /// <summary>坏选项在文件访问前拒绝，不提供绕过严格检查的文件入口。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidOptionsAreRejectedBeforeFileAccess(bool nullOptions)
    {
        using Report report = await Report.FromStringAsync("""{"pages":[]}""");
        var document = report.Document;
        if (nullOptions) await Assert.ThrowsAsync<ArgumentNullException>(() => report.LoadAsync("missing.frx", (ReportLoadOptions)null!));
        else await Assert.ThrowsAsync<ArgumentException>(() => report.LoadAsync("missing.frx", new ReportLoadOptions { ConvertBusinessObjectHierarchy = true }));
        Assert.Same(document, report.Document);
    }

    /// <summary>已释放实例不访问任何模板文件。</summary>
    [Fact]
    public async Task DisposedReportRejectsFileLoad()
    {
        Report report = new(); report.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.LoadAsync("missing.frx", StrictMigration()));
    }

    /// <summary>正文不包含编码前导，但流与Base64保持原字节；业务字段里的零宽标记不删除。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task StringBoundaryDoesNotDuplicateBytePreamble(string format)
    {
        using Report report = await Report.FromStringAsync("""{"name":"\uFEFF业务字段","pages":[]}""");
        string text = await report.SaveContentAsync("template." + format);
        Assert.False(text.StartsWith('\uFEFF'));
        Assert.Equal(text, await report.SaveToStringAsync("template." + format));
        using MemoryStream stream = new(); await report.SaveAsync(stream, "template." + format);
        byte[] bytes = stream.ToArray();
        Assert.Equal(bytes, Convert.FromBase64String(await report.SaveToStringBase64Async("template." + format)));
        Assert.Equal(format != "json", bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        string path = await FixtureAsync(text, format);
        using Report loaded = new(); await loaded.LoadAsync(path, new ReportLoadOptions { RejectUnsupportedContent = true });
        Assert.Equal("\uFEFF业务字段", loaded.Document.Name);
    }

    private static ReportLoadOptions StrictMigration() => new() { ConvertBusinessObjectHierarchy = true, RejectUnsupportedContent = true };
    private static Task<string> NativeAsync() => File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-business-hierarchy.frx"));
    private static string[] Values(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
        .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text).ToArray();
    private static void Exclusive(string path) { using FileStream stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }

    /// <summary>只创建本测试的新合成文件并保留故障现场，不清理任何旧包或其他临时目录。</summary>
    private static async Task<string> FixtureAsync(string content, string extension)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ArtsReport.FileLoad-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "template." + extension);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(true));
        return path;
    }
}

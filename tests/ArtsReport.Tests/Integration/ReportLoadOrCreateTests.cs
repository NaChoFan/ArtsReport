using System.Data;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Integration;

/// <summary>验证单据设计时从指定路径打开或新建模板，使用与桌面窗口相同的输入和保存入口。</summary>
public sealed class ReportLoadOrCreateTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ArtsReport.OpenOrCreate-");

    /// <summary>仅清理由本用例独占的临时目录及其合成模板。</summary>
    public void Dispose() => _root.Delete(recursive: true);

    /// <summary>未保存时不创建任何文件。首次设计可直接绑定表，保存后原格式重开仍保留字段，不保存业务行。</summary>
    /// <param name="fileName">指定目标格式的模板文件名。</param>
    /// <returns>检查设计器数据快照及磁盘往返的任务。</returns>
    [Theory]
    [InlineData("receipt.artsreport.json")]
    [InlineData("receipt.artsreport.xml")]
    [InlineData("receipt.frx")]
    public async Task NewDraftSupportsImmediateRegistrationAndDesignerRoundTrip(string fileName)
    {
        string directory = Path.Combine(_root.FullName, "templates");
        string path = Path.Combine(directory, fileName);
        using Report report = new();
        using DataSet data = new();
        DataTable items = data.Tables.Add("Items");
        items.Columns.Add("Label");
        items.Rows.Add("SAMPLE_ROW_ONLY");

        await report.LoadOrCreateAsync(path);
        report.RegisterData(data, "ds", enableAllTables: true);
        Assert.Equal(path, report.FileName);
        var page = Assert.Single(report.Document.Pages);
        Assert.Equal(new[] { ReportBandKind.PageHeader, ReportBandKind.Data, ReportBandKind.PageFooter },
            page.Bands.Select(band => band.Kind));
        var input = await report.GetDesignerInputAsync(default);
        Assert.Contains("SAMPLE_ROW_ONLY", input.PreviewDataContent!);
        Assert.DoesNotContain("SAMPLE_ROW_ONLY", input.TemplateContent);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            report.SaveDesignerContentAsync(input.TemplateContent, new CancellationToken(true)));
        Assert.False(Directory.Exists(directory));

        Assert.Equal(path, await report.SaveDesignerContentAsync(input.TemplateContent, default));
        Assert.DoesNotContain("SAMPLE_ROW_ONLY", await File.ReadAllTextAsync(path));
        using Report reopened = new();
        await reopened.LoadOrCreateAsync(path);
        Assert.Equal(path, reopened.FileName);
        var source = Assert.Single(reopened.Document.DataSources);
        Assert.Equal("ds.Items", source.ReferenceName);
        Assert.Equal("Label", Assert.Single(source.Fields).Name);
    }

    /// <summary>先保存的窗口拥有文件，后保存的草稿通过设计器或程序提交都不能覆盖它。成功保存后可正常修改。</summary>
    /// <param name="throughDesigner">冲突的一方是否由桌面设计器提交。</param>
    /// <returns>检查首次提交、再次保存和冲突后状态的任务。</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstSaveDoesNotOverwriteAnotherSession(bool throughDesigner)
    {
        string path = Path.Combine(_root.FullName, "templates", "receipt.json");
        using Report first = new();
        using Report second = new();
        await first.LoadOrCreateAsync(path);
        await second.LoadOrCreateAsync(path);
        var original = second.Document;
        var input = await second.GetDesignerInputAsync(default);
        await first.SaveAsync(path);
        first.Document.Name = "已保存的第二版";
        await first.SaveAsync(path);

        if (throughDesigner)
            await Assert.ThrowsAnyAsync<IOException>(() => second.SaveDesignerContentAsync(input.TemplateContent, default));
        else
            await Assert.ThrowsAnyAsync<IOException>(() => second.SaveAsync(path));
        Assert.Same(original, second.Document);
        Assert.Equal(path, second.FileName);
        using Report persisted = await Report.FromFileAsync(path);
        Assert.Equal(first.Document.Name, persisted.Document.Name);
        Assert.Single(_root.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    /// <summary>取消、无效扩展名、损坏文件及有损导入都不能替换当前模板、准备页和保存目标。</summary>
    /// <returns>检查失败后原会话仍可使用的任务。</returns>
    [Fact]
    public async Task FailedOpenPreservesDocumentAndSaveTarget()
    {
        string target = Path.Combine(_root.FullName, "original.json");
        using Report report = new();
        await Assert.ThrowsAsync<FileNotFoundException>(() => report.LoadAsync(target));
        await report.LoadOrCreateAsync(target);
        var document = report.Document;
        await report.PrepareAsync();
        var prepared = report.PreparedPages;

        string next = Path.Combine(_root.FullName, "next.frx");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.LoadOrCreateAsync(next, new CancellationToken(true)));
        await Assert.ThrowsAsync<ArgumentException>(() => report.LoadOrCreateAsync(next + ".txt"));
        await File.WriteAllTextAsync(next, "<Report>");
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadOrCreateAsync(next));
        Assert.Equal("<Report>", await File.ReadAllTextAsync(next));
        string unsupported = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "unsupported-native-business-hierarchy.frx");
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadOrCreateAsync(unsupported));
        Assert.Contains("FRX_BUSINESS_OBJECT_HIERARCHY_UNSUPPORTED", error.Message);
        Assert.Same(document, report.Document);
        Assert.Same(prepared, report.PreparedPages);
        Assert.Equal(target, report.FileName);
        Assert.False(File.Exists(target));
    }
}

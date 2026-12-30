using System.Data;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;

namespace ArtsReport.Tests.Integration;

/// <summary>验证宿主注册的数据集和显式样本可用于设计器 F5，预览行不写入模板。</summary>
public sealed class ReportDesignerPreviewDataTests
{
    private const string Template = """{"dataSources":[{"name":"Rows","kind":"Sql","query":"不执行","fields":[{"name":"Name"}]}],"pages":[{"bands":[{"kind":"Data","height":20,"dataSourceName":"Rows","components":[{"$type":"text","width":60,"height":8,"expression":"[Fields.Name]"}]}]}]}""";
    private const string Data = """{"version":1,"dataSources":{"Rows":[{"Name":"EXPLICIT_ONLY"}]}}""";
    private const string SalesTemplate = """
        {"dataSources":[{"name":"Rows","referenceName":"Sales.Items","kind":"Object"}],
         "pages":[{"bands":[{"name":"Details","kind":"Data","height":25}]}]}
        """;

    /// <summary>从注册域匹配到内部源名，拖入字段后 F5 可逐行预览，禁用表、禁用列和已删除记录不进入设计器。</summary>
    /// <returns>检查设计器输入、预览 HTML 和保存内容的任务。</returns>
    [Fact]
    public async Task RegisteredDataSetSuppliesDraggedFieldValuesWithoutExplicitPreview()
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        var items = data.Tables["Items"]!;
        items.Columns.Add("Price", typeof(decimal));
        items.Columns.Add("Private", typeof(string));
        items.Rows[0]["Private"] = "HIDDEN_COLUMN";
        items.Rows.Add("SECOND_ITEM", 19.25m, DBNull.Value);
        var deleted = items.Rows.Add("DELETED_ITEM");
        data.AcceptChanges();
        deleted.Delete();
        data.Tables.Add("Empty").Columns.Add("Code");
        data.Tables.Add("Hidden").Columns.Add("Code");
        data.Tables["Hidden"]!.Rows.Add("HIDDEN_TABLE");
        report.RegisterData(data, "Sales", enableAllTables: true);
        report.Document.FindDataSource("Hidden")!.Enabled = false;
        report.Document.FindDataSource("Rows")!.Fields.Single(field => field.Name == "Private").Enabled = false;
        report.Document.FindDataSource("Rows")!.Fields.Add(new() { Name = "OtherName", Path = "Private" });

        var input = await ReadInputAsync(report);
        Assert.NotNull(input.Data);
        Assert.DoesNotContain("FIRST_ITEM", input.Template);
        Assert.DoesNotContain("HIDDEN_COLUMN", input.Data);
        Assert.DoesNotContain("HIDDEN_TABLE", input.Data);
        Assert.DoesNotContain("DELETED_ITEM", input.Data);
        using var json = JsonDocument.Parse(input.Data);
        var sources = json.RootElement.GetProperty("dataSources");
        Assert.Equal(2, sources.EnumerateObject().Count());
        Assert.Empty(sources.GetProperty("Empty").EnumerateArray());
        var rows = sources.GetProperty("Rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.False(rows[0].TryGetProperty("Private", out _));
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("Price").ValueKind);
        Assert.Equal(19.25m, rows[1].GetProperty("Price").GetDecimal());

        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(input.Template, "sales.artsreport.json", input.Data);
        Assert.Null(state.ErrorMessage);
        var source = state.Report.FindDataSource("Rows")!;
        var band = Assert.Single(state.Report.Pages[0].Bands);
        state.BeginDataFieldDrag(source, source.Fields.Single(field => field.Name == "Name"));
        state.DropDataField(band, 5, 5);
        Assert.Equal("Rows", band.DataSourceName);
        string html = await state.PreviewHtmlAsync();
        Assert.Contains("FIRST_ITEM", html);
        Assert.Contains("SECOND_ITEM", html);
        Assert.DoesNotContain("FIRST_ITEM", await state.CaptureSavePointAsync());
    }

    /// <summary>显式样本优先，替换失败不能回退到业务行。清除预览后也不再提供本次注册的数据。</summary>
    /// <returns>检查显式样本优先级和撤销行为的任务。</returns>
    [Fact]
    public async Task ExplicitPreviewOverridesRegisteredRowsAndClearWithholdsBoth()
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        report.RegisterData(data, "Sales");
        Assert.Contains("FIRST_ITEM", (await ReadInputAsync(report)).Data!);
        await report.SetDesignerPreviewDataAsync(Data);
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.SetDesignerPreviewDataAsync("bad"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
        report.ClearDesignerPreviewData();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>混合来源缺表时不传部分记录，覆盖运行绑定或重新加载同名源后不能复用先前的表。</summary>
    /// <returns>检查自动预览和当前模板、运行绑定一致性的任务。</returns>
    [Fact]
    public async Task AutomaticPreviewRequiresCurrentTablesForEveryEnabledSource()
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        report.RegisterData(data, "Sales");
        var other = new ReportDataSource { Name = "Other", Kind = ReportDataSourceKind.Sql, Query = "不得执行" };
        report.Document.DataSources.Add(other);
        Assert.Null((await ReadInputAsync(report)).Data);
        other.Enabled = false;
        Assert.Contains("FIRST_ITEM", (await ReadInputAsync(report)).Data!);
        report.RegisterJsonData("Rows", "[]");
        Assert.Null((await ReadInputAsync(report)).Data);
        report.RegisterData(data, "Sales");
        Assert.Contains("FIRST_ITEM", (await ReadInputAsync(report)).Data!);
        await report.LoadFromStringAsync(SalesTemplate);
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>每次打开使用最新行，保留金额和日期精度。注册后新增的未声明列和运行参数不得进入设计器。</summary>
    /// <returns>验证整表的版本、数据类型和替代绑定的任务。</returns>
    [Fact]
    public async Task TableSnapshotRefreshesOnOpenAndDoesNotExpandDataViews()
    {
        using Report report = await Report.FromStringAsync(Template);
        using DataTable rows = new("Rows");
        rows.Columns.Add("Name", typeof(string));
        rows.Columns.Add("Total", typeof(decimal));
        rows.Columns.Add("At", typeof(DateTimeOffset));
        var at = new DateTimeOffset(2026, 10, 1, 12, 30, 5, TimeSpan.FromHours(8)).AddTicks(24);
        const decimal total = 12345678901234567890.12345678m;
        rows.Rows.Add("INITIAL", total, at);
        report.RegisterData(rows, "Rows");
        report.SetParameter("Private", "HIDDEN_PARAMETER");
        rows.Columns.Add("Later", typeof(string));
        rows.Rows[0]["Later"] = "HIDDEN_LATER";
        var input = await report.GetDesignerInputAsync(default);
        Assert.NotNull(input.PreviewDataContent);
        Assert.DoesNotContain("HIDDEN", input.PreviewDataContent);
        using var first = JsonDocument.Parse(input.PreviewDataContent);
        var item = first.RootElement.GetProperty("dataSources").GetProperty("Rows")[0];
        Assert.Equal(total, item.GetProperty("Total").GetDecimal());
        Assert.Equal(at, item.GetProperty("At").GetDateTimeOffset());
        rows.Rows[0]["Name"] = "UPDATED";
        Assert.Contains("UPDATED", (await ReadInputAsync(report)).Data!);
        Assert.Equal("INITIAL", item.GetProperty("Name").GetString());
        using DataView view = new(rows) { RowFilter = "Name = 'OTHER'" };
        report.RegisterData(view, "Rows");
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>数据过多时不能悄悄截短导致合计错误，显式样本和只传字段均可跳过整表读取。</summary>
    /// <returns>验证容量保护不会损坏原表和下次设计输入的任务。</returns>
    [Fact]
    public async Task OversizedTableRequiresSmallerSampleOrSchemaOnly()
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        var items = data.Tables[0];
        for (int i = 0; i < 1000; i++) items.Rows.Add("EXTRA");
        report.RegisterData(data, "Sales");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadInputAsync(report));
        Assert.Equal(1001, items.Rows.Count);
        items.Clear();
        items.Rows.Add(new string('x', 1024 * 1024));
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadInputAsync(report));
        await report.SetDesignerPreviewDataAsync(Data);
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        report.ClearDesignerPreviewData();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>三种容量限制都允许用户选择只带字典继续，拒绝时不打开；选择不改变下次自动预览。</summary>
    /// <param name="limit">触发上限的资源类型。</param>
    /// <param name="expected">对用户展示的限制值。</param>
    /// <returns>检验容量提示、模板内容、下一次窗口与业务绑定的任务。</returns>
    [Theory]
    [InlineData("rows", "1000")]
    [InlineData("size", "1 MiB")]
    [InlineData("sources", "32")]
    public async Task SchemaOnlyConfirmationAppliesToOneWindow(string limit, string expected)
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        var items = data.Tables[0];
        switch (limit)
        {
            case "rows":
                for (int i = 0; i < 1000; i++) items.Rows.Add("EXTRA");
                break;
            case "size":
                items.Rows.Add(new string('x', 1024 * 1024));
                break;
            case "sources":
                for (int i = 0; i < 32; i++) data.Tables.Add($"Other{i}").Columns.Add("Name");
                break;
        }
        report.RegisterData(data, "Sales", enableAllTables: true);
        int prompts = 0;
        var input = await report.GetInteractiveDesignerInputAsync(message =>
        {
            prompts++;
            Assert.Contains(expected, message);
            Assert.Contains("仅编辑字段和版式", message);
            Assert.DoesNotContain("FIRST_ITEM", message);
            return Task.FromResult(true);
        }, default);
        Assert.Equal(1, prompts);
        Assert.NotNull(input);
        Assert.Null(input.PreviewDataContent);
        Assert.DoesNotContain("FIRST_ITEM", input.TemplateContent);
        using var reopened = await Report.FromStringAsync(input.TemplateContent);
        Assert.Contains(reopened.Document.FindDataSource("Rows")!.Fields, field => field.Name == "Name");
        Assert.Null(await report.GetInteractiveDesignerInputAsync(_ => Task.FromResult(false), default));
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ReadInputAsync(report));
        if (limit == "sources")
            report.Document.FindDataSource("Other0")!.Enabled = false;
        else
            items.Rows.RemoveAt(items.Rows.Count - 1);
        Assert.Contains("FIRST_ITEM", (await ReadInputAsync(report)).Data!);
    }

    /// <summary>确认框等待期间换稿、撤销授权或取消均不可将旧确认应用于新输入。</summary>
    /// <param name="change">模拟用户确认期间的会话变化。</param>
    /// <returns>检查初始化被阻止的任务。</returns>
    [Theory]
    [InlineData("document")]
    [InlineData("revoke")]
    [InlineData("cancel")]
    public async Task SchemaOnlyConfirmationMustBelongToCurrentDocument(string change)
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        data.Tables[0].Rows.Add(new string('x', 1024 * 1024 + 1));
        report.RegisterData(data, "Sales");
        using CancellationTokenSource cancel = new();
        var opening = report.GetInteractiveDesignerInputAsync(async _ =>
        {
            if (change == "document") await report.LoadFromStringAsync(SalesTemplate);
            else if (change == "revoke") report.ClearDesignerPreviewData();
            else cancel.Cancel();
            return true;
        }, cancel.Token);
        if (change == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => opening);
    }

    /// <summary>异常数值和显式授权失效必须报错，不能伪装成容量问题申请无数据打开。</summary>
    /// <returns>检查非容量错误不会触发降级提示的任务。</returns>
    [Fact]
    public async Task SchemaOnlyPromptNeverBypassesExplicitOrInvalidInput()
    {
        using Report report = await Report.FromStringAsync(SalesTemplate);
        using DataSet data = CreateSalesData();
        data.Tables[0].Columns.Add("Number", typeof(double));
        data.Tables[0].Rows[0]["Number"] = double.NaN;
        report.RegisterData(data, "Sales");
        Func<string, Task<bool>> forbidden = _ => throw new Xunit.Sdk.XunitException("不应询问降级。");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.GetInteractiveDesignerInputAsync(forbidden, default));
        await report.SetDesignerPreviewDataAsync(Data);
        Assert.Equal(Data, (await report.GetInteractiveDesignerInputAsync(forbidden, default))!.PreviewDataContent);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.SetDesignerPreviewDataAsync("bad"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.GetInteractiveDesignerInputAsync(forbidden, default));
    }

    /// <summary>创建与模板内部名称不同的宿主表，用于检查按注册域和表名查找数据。</summary>
    /// <returns>仅含一条合成商品明细的数据集，由调用方释放。</returns>
    private static DataSet CreateSalesData()
    {
        DataSet data = new("Sales");
        var items = data.Tables.Add("Items");
        items.Columns.Add("Name");
        items.Rows.Add("FIRST_ITEM");
        return data;
    }

    /// <summary>原生窗口实际配对入口传输显式数据，设计器可预览且模板不含值。</summary>
    [Fact]
    public async Task ExplicitInputReachesActualDesignerPreview()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        var input = await ReadInputAsync(report);
        Assert.Equal(Data, input.Data);
        Assert.DoesNotContain("EXPLICIT_ONLY", input.Template);
        DesignerState state = new();
        await state.OpenTemplateWithPreviewDataAsync(input.Template, "report.json", input.Data!);
        Assert.Null(state.ErrorMessage);
        Assert.Contains("EXPLICIT_ONLY", await state.PreviewHtmlAsync());
    }

    /// <summary>开始替换后失败必须保持受控锁定，不静默复用旧数据或回退SQL。</summary>
    [Fact]
    public async Task BadReplacementBlocksOpenUntilExplicitReset()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.SetDesignerPreviewDataAsync("bad"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
        await report.SetDesignerPreviewDataAsync(Data);
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        report.ClearDesignerPreviewData();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>预取消不撤销已有数据，重新加载同名报告则释放旧授权。</summary>
    [Fact]
    public async Task PreCancellationPreservesButLoadAndClearRelease()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        using CancellationTokenSource cancel = new(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SetDesignerPreviewDataAsync("bad", cancel.Token));
        Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        await report.LoadFromStringAsync(Template);
        Assert.Null((await ReadInputAsync(report)).Data);
        await report.SetDesignerPreviewDataAsync(Data);
        report.Clear();
        Assert.Null((await ReadInputAsync(report)).Data);
    }

    /// <summary>新建未加载不得设置数据，释放后设置/读取均拒绝。</summary>
    [Fact]
    public async Task LoadedAndLiveInstanceRequired()
    {
        using Report report = new();
        await Assert.ThrowsAsync<InvalidOperationException>(() => report.SetDesignerPreviewDataAsync(Data));
        report.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => report.SetDesignerPreviewDataAsync(Data));
    }

    /// <summary>同名源对象被替换不能借旧数据，架构缺源不能降级默认取数。</summary>
    [Fact]
    public async Task RecreatedSourceInvalidatesInput()
    {
        using Report report = await Report.FromStringAsync(Template);
        await report.SetDesignerPreviewDataAsync(Data);
        report.Document.DataSources[0] = new() { Name = "Rows" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
    }

    /// <summary>设计保存替换模型后释放旧JSON，但继续要求显式数据；不能借保存悄悄退出受控模式。</summary>
    [Fact]
    public async Task DesignSaveReleasesDataButKeepsControlledRequirement()
    {
        using Report report = await Report.FromStringAsync(Template);
        string path = Path.Combine(Path.GetTempPath(), $"artsreport-preview-{Guid.NewGuid():N}.artsreport.json");
        report.FileName = path;
        try
        {
            await report.SetDesignerPreviewDataAsync(Data);
            await report.SaveDesignerContentAsync(Template, CancellationToken.None);
            Assert.DoesNotContain("EXPLICIT_ONLY", await File.ReadAllTextAsync(path));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ReadInputAsync(report));
            await report.SetDesignerPreviewDataAsync(Data);
            Assert.Equal(Data, (await ReadInputAsync(report)).Data);
        }
        finally { File.Delete(path); } // 仅本测试明确创建的唯一临时文件；不触及任何ReportTemp。
    }

    /// <summary>通过桌面窗口共用入口取得同一次打开的模板与预览快照。</summary>
    private static async Task<(string Template, string? Data)> ReadInputAsync(Report report)
    {
        var input = await report.GetDesignerInputAsync(CancellationToken.None);
        return (input.TemplateContent, input.PreviewDataContent);
    }
}

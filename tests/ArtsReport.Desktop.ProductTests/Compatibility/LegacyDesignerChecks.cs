using System.Data;
using System.IO;
using System.Runtime.InteropServices;
using ArtsReport.Core;
using ArtsReport.Desktop.Shared.Designer;
using ArtsReport.Layout;
using ProductReport = ArtsReport.Wpf.Report;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>用临时 FRX 文件验证兼容设计会话的真实提交边界，不显示窗口或启动 WebView。</summary>
internal static class LegacyDesignerChecks
{
    /// <summary>仅在当前测试输出的独立子目录操作合成模板，运行结束清除本次文件。</summary>
    /// <returns>全部设计文件与加载器路径检查完成的任务。</returns>
    internal static async Task RunAsync()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "ReportTemp", "legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            CheckLoaderPaths(root);
            using DataSet data = new();
            DataTable items = data.Tables.Add("Items");
            items.Columns.Add("ItemName", typeof(string));
            items.Rows.Add("仅用于运行时的业务值");
            string path = Path.Combine(root, "new.frx");
            await CreateTemplateAsync(path, data);
            await UpdateTemplateAsync(path, data);
            Check(!Directory.EnumerateFiles(root, "*.pending").Any(), "保存残留临时文件。");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>只检查路径优先级，空文件不作为原生库装载。</summary>
    /// <param name="root">本次测试的隔离目录。</param>
    private static void CheckLoaderPaths(string root)
    {
        const string loader = "WebView2Loader.dll";
        string architecture = "win-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string nested = Path.Combine(root, "runtimes", architecture, "native");
        File.WriteAllBytes(Path.Combine(root, loader), []);
        Check(WebView2Runtime.ResolveLoaderDirectory(root) == root, "未识别 RID 发布的平铺加载器。");
        Directory.CreateDirectory(nested);
        File.WriteAllBytes(Path.Combine(nested, loader), []);
        Check(WebView2Runtime.ResolveLoaderDirectory(root) == nested, "已有分架构目录应优先。");
    }

    /// <summary>验证新文件先占保护、预取消、同一会话重复保存及数据字典独立落盘。</summary>
    /// <param name="path">测试新建目标。</param>
    /// <param name="data">仅运行时持有的合成业务表。</param>
    /// <returns>首次保存及重复保存均已验证的任务。</returns>
    private static async Task CreateTemplateAsync(string path, DataSet data)
    {
        using ProductReport report = new();
        await report.LoadContentAsync(await report.GetDesignerTemplateContentAsync(default), "draft.json");
        report.RegisterData(data, "ds", true);
        report.FileName = path;
        report.ProtectDesignerFile(isNew: true);
        ReportBand band = report.Document.Pages.Single().Bands.Single(item => item.Kind == ReportBandKind.Data);
        band.DataSourceName = "Items";
        band.Components.Add(new TextObject { Name = "ItemLabel", Width = 90, Height = 8, Expression = "[Fields.ItemName]" });
        string draft = (await report.GetDesignerInputAsync(default)).TemplateContent;
        Check(!File.Exists(path), "打开设计时不应创建空文件。");
        await RejectAsync<OperationCanceledException>(() => report.SaveDesignerContentAsync(draft, new CancellationToken(true)));
        Check(!File.Exists(path), "取消保存不应创建文件。");

        // 模拟其他窗口先保存了同一文件，后到的会话不能覆盖它。
        await File.WriteAllTextAsync(path, "先到的文件");
        await RejectAsync<IOException>(() => report.SaveDesignerContentAsync(draft, default));
        Check(await File.ReadAllTextAsync(path) == "先到的文件", "首次保存覆盖了并发创建的模板。");
        File.Delete(path);
        Check(await report.SaveDesignerContentAsync(draft, default) == path, "新模板保存未使用指定路径。");
        byte[] first = await File.ReadAllBytesAsync(path);
        Check(Backups(path).Length == 0, "首次创建不应伪造备份。");
        Check(!(await File.ReadAllTextAsync(path)).Contains("仅用于运行时的业务值", StringComparison.Ordinal), "业务行写入了模板。");
        report.Document.Name = "新模板第二版";
        await report.SaveDesignerContentAsync(await report.SaveContentAsync("draft.json"), default);
        Check(Enumerable.SequenceEqual(first, await File.ReadAllBytesAsync(Backups(path).Single())), "重复保存未保留首版原始字节。");
    }

    /// <summary>从 FRX 重开并重新注册数据，验证拒绝丢失绑定的草稿、文件占用、备份版本及改址保护。</summary>
    /// <param name="path">已保存的 FRX。</param>
    /// <param name="data">上次保存后仍由宿主持有的数据集。</param>
    /// <returns>原模板完整性及重复打开检查完成的任务。</returns>
    private static async Task UpdateTemplateAsync(string path, DataSet data)
    {
        using ProductReport report = new();
        await report.LoadAsync(path);
        // 重新注册会补齐字典，必须先断言磁盘文件自身已经携带表和列信息。
        var source = report.Document.DataSources.Single();
        Check(source.ReferenceName == "ds.Items" && source.Fields.Single().Name == "ItemName", "FRX 重开后注册表或列丢失。");
        report.RegisterData(data, "ds", true);
        report.ProtectDesignerFile(isNew: false);
        byte[] before = await File.ReadAllBytesAsync(path);
        string[] previous = Backups(path);
        Check(previous.Length == 1, "只读打开已有模板不应生成备份。");
        var original = report.Document;
        await RejectAsync<InvalidDataException>(() => report.SaveDesignerContentAsync("""{"pages":[{}]}""", default));
        string draft = await report.SaveContentAsync("draft.json");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await RejectAsync<IOException>(() => report.SaveDesignerContentAsync(draft, default));
        Check(ReferenceEquals(original, report.Document) && Enumerable.SequenceEqual(before, await File.ReadAllBytesAsync(path)),
            "失败提交改变了内存模型或原文件。");
        await report.SaveDesignerContentAsync(draft, default);
        string backup = Backups(path).Except(previous).Single();
        Check(Enumerable.SequenceEqual(before, await File.ReadAllBytesAsync(backup)), "替换原模板未备份原始字节。");
        var layout = await report.PrepareAsync();
        TextLayoutContent label = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Select(component => component.Content).OfType<TextLayoutContent>().Single();
        Check(label.Text == "仅用于运行时的业务值", "保存替换模型后未保留宿主数据绑定。");
        string other = path + ".other.frx";
        await File.WriteAllTextAsync(other, "改址冲突");
        report.FileName = other;
        await RejectAsync<IOException>(() => report.SaveDesignerContentAsync(draft, default));
        Check(await File.ReadAllTextAsync(other) == "改址冲突", "改址后沿用了上一个文件的覆盖权限。");
    }

    /// <summary>只枚举指定原件在同一目录的独立备份版本。</summary>
    /// <param name="path">受保护文件的绝对路径。</param>
    /// <returns>匹配该文件的备份路径。</returns>
    private static string[] Backups(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.bak");

    /// <summary>确认被拒绝的提交报告约定的具体异常，其他错误照常传播。</summary>
    /// <typeparam name="TException">预期拒绝保存的异常。</typeparam>
    /// <param name="action">执行真实文件保存的操作。</param>
    /// <returns>仅捕获预期异常才正常完成。</returns>
    private static async Task RejectAsync<TException>(Func<Task> action) where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"保存未按预期抛出 {typeof(TException).Name}。");
    }

    /// <summary>中止任何违反模板保护约定的测试。</summary>
    /// <param name="condition">本项必须满足的断言。</param>
    /// <param name="message">断言失败时报告的原因。</param>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

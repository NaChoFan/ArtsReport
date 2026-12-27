using System.Text;
using Report = ArtsReport.WinForms.Report;

namespace ArtsReport.WinForms.ProductTests.Designer;

// 使用真实产品DLL验证文件来源生命周期，不构造窗口，不访问业务数据或打印设备。
internal static class DesignerFileOriginChecks
{
    internal static async Task<int> RunAsync()
    {
        int checks = 0;
        void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        const string content = "{\"name\":\"来源验证\",\"pages\":[{\"name\":\"Page1\",\"bands\":[]}]}";
        string root = Path.Combine(AppContext.BaseDirectory, "ReportTemp", "origin-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(root, "other");
        string original = Path.Combine(root, "original.artsreport.json");
        string hint = Path.Combine(root, "format-hint.artsreport.json");
        string previousDirectory = Environment.CurrentDirectory;
        string? generated = null;
        Directory.CreateDirectory(other);
        try
        {
            using Report report = new();
            Check(report.FileName is null, "新实例不应继承文件来源。");
            await report.LoadContentAsync(content, "draft.json");
            await report.SaveAsync(original);
            Check(report.FileName == original, "成功文件保存未记录来源。");
            await report.LoadAsync(Path.GetRelativePath(previousDirectory, original));
            Check(report.FileName == original, "相对路径加载没有固定为绝对来源。");
            Environment.CurrentDirectory = other;
            try { await report.SaveDesignerContentAsync(content.Replace("来源验证", "路径未漂移", StringComparison.Ordinal), default); }
            finally { Environment.CurrentDirectory = previousDirectory; }
            using (Report reopened = new())
            {
                await reopened.LoadAsync(original);
                Check(reopened.Document.Name == "路径未漂移", "工作目录变化使设计保存离开原文件。");
            }
            var document = report.Document;
            byte[] beforeLockedSave = await File.ReadAllBytesAsync(original);
            bool lockedSaveRejected = false;
            // 真实Windows独占句柄不允许替换原文件，覆盖写失败不能被当作模型提交成功。
            using (FileStream locked = new(original, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { await report.SaveDesignerContentAsync(content.Replace("来源验证", "锁定不应保存", StringComparison.Ordinal), default); }
                // Windows覆盖重命名可能映射为权限拒绝或共享冲突，二者都必须进一步验证旧字节/模型。
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { lockedSaveRejected = true; }
            }
            Check(lockedSaveRejected, "原文件被独占时没有明确拒绝保存。");
            Check(Enumerable.SequenceEqual(beforeLockedSave, await File.ReadAllBytesAsync(original)), "替换失败破坏原文件字节。");
            Check(ReferenceEquals(document, report.Document) && report.FileName == original, "文件替换失败却改变模型或来源。");
            Check(Directory.GetFiles(root, "*.artsreport.pending").Length == 0, "失败后遗留了本次临时文件。");
            try { await report.LoadAsync(Path.Combine(root, "missing.json")); throw new Exception("缺失文件未拒绝。"); }
            catch (FileNotFoundException) { checks++; }
            Check(report.FileName == original && ReferenceEquals(document, report.Document), "失败加载改变原模型或来源。");
            using (CancellationTokenSource canceled = new())
            {
                canceled.Cancel();
                try { await report.LoadAsync(original, canceled.Token); throw new Exception("预取消未拒绝。"); }
                catch (OperationCanceledException) { checks++; }
            }
            Check(report.FileName == original && ReferenceEquals(document, report.Document), "取消加载改变原模型或来源。");
            await report.LoadContentAsync(content, hint);
            Check(report.FileName is null && !File.Exists(hint), "正文格式提示被误当作文件授权。");
            await report.LoadAsync(original);
            using (MemoryStream stream = new(Encoding.UTF8.GetBytes(content))) await report.LoadAsync(stream, hint);
            Check(report.FileName is null && !File.Exists(hint), "流格式提示保留了上一份文件来源。");
            await report.LoadAsync(original);
            await report.LoadFromStringAsync(content, hint);
            Check(report.FileName is null, "字符串加载仍指向上一份文件。");
            await report.LoadAsync(original);
            report.Clear();
            Check(report.FileName is null, "Clear未清除模板保存来源。");
            generated = await report.SaveDesignerContentAsync(content, default);
            Check(Path.GetDirectoryName(generated) == Path.Combine(AppContext.BaseDirectory, "ReportTemp") && generated != original,
                "Clear后新设计误写旧模板，而非程序ReportTemp。");
            using Report finalOriginal = new();
            await finalOriginal.LoadAsync(original);
            Check(finalOriginal.Document.Name == "路径未漂移", "新设计破坏了已解除来源的旧文件。");
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
            // 只清理本测试创建的确定文件与空目录，不递归删除程序目录或用户模板。
            if (generated is not null && File.Exists(generated)) File.Delete(generated);
            if (File.Exists(original)) File.Delete(original);
            if (File.Exists(hint)) File.Delete(hint);
            Directory.Delete(other);
            Directory.Delete(root);
        }
        return checks;
    }
}

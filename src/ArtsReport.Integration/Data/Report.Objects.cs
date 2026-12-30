using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>创建实例并从文件加载，失败释放新实例；使用现有严格模板入口，不执行模板脚本。</summary>
    public static Task<Report> FromFileAsync(string path, CancellationToken cancellationToken = default)
        => CreateLoadedAsync(report => report.LoadAsync(path, cancellationToken), cancellationToken);

    /// <summary>从调用方流创建实例，不关闭输入流；无法定位的流应明确指定格式文件名。</summary>
    public static Task<Report> FromStreamAsync(Stream stream, string? fileName = null, CancellationToken cancellationToken = default)
        => CreateLoadedAsync(report => report.LoadAsync(stream, fileName, cancellationToken), cancellationToken);

    /// <summary>从UTF8正文/Base64创建实例，省略格式自动识别JSON/XML/FRX；失败释放新实例，不自动执行模板脚本。</summary>
    public static Task<Report> FromStringAsync(string content, string? fileName = null, CancellationToken cancellationToken = default)
        => CreateLoadedAsync(report => report.LoadFromStringAsync(content, fileName, cancellationToken), cancellationToken);

    private static async Task<Report> CreateLoadedAsync(Func<Report, Task> load, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Report report = new();
        try { await load(report).ConfigureAwait(false); return report; }
        catch { report.Dispose(); throw; }
    }

    /// <summary>按名称忽略大小写查找页面/带/嵌套容器组件，其后查参数/源/关系/样式；返回原模型对象，未知为null。</summary>
    /// <remarks>采用页面先序首个匹配，不搜索准备布局或独立内联子报表命名域，不加载外部模板；返回类型不是FastReport.Base。</remarks>
    public object? FindObject(string name)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        foreach (var (item, _) in EnumerateTemplateNodes(Document, includePaths: false))
        {
            string? objectName = item switch
            {
                ReportPage page => page.Name,
                ReportBand band => band.Name,
                ReportComponent component => component.Name,
                _ => null,
            };
            if (string.Equals(objectName, name, StringComparison.OrdinalIgnoreCase)) return item;
        }
        return (object?)Document.FindParameter(name) ?? Document.FindDataSource(name) ??
            (object?)Document.DataRelations.FirstOrDefault(relation => string.Equals(relation.Name, name, StringComparison.OrdinalIgnoreCase)) ??
            Document.Styles.FirstOrDefault(style => string.Equals(style.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>清除模板、运行绑定/参数、脚本引用、表身份和准备结果，实例可重用；保留注入窗口/打印适配器。</summary>
    /// <remarks>不删除外部文件，不撤回已经提交到打印队列的作业。</remarks>
    public void Clear()
    {
        ThrowIfDisposed(); EnsurePreparationIdle(); ClearGraphRegistrations(); ReplaceDocument(new());
        _data.Parameters = new(); _data.ObjectSources.Clear(); _data.InlineJsonSources.Clear(); _data.RequiredFields.Clear();
        _assemblies.Clear(); _prepared = null; _preparedInfo = new(); _preparedHasUnmappedMetadata = false; Volatile.Write(ref _aborted, false);
        _unloadedMaxPages = 0;
    }
}

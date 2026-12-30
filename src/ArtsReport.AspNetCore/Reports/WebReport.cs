using System.Data;
using ArtsReport.AspNetCore.Storage;
using ArtsReport.Integration;
using ArtsReport.Serialization;
using Microsoft.AspNetCore.Http;

namespace ArtsReport.AspNetCore;

/// <summary>每个业务请求创建一个实例，加载一个模板，绑定供设计或输出使用的数据。</summary>
/// <remarks>结果可在本实例释放后执行。调用设计入口时，注册的样本和参数将发送给当前设计人员。</remarks>
public sealed partial class WebReport : IDisposable
{
    private readonly HashSet<string> references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> json = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object?> parameters = new(StringComparer.OrdinalIgnoreCase);
    private string? path;
    private string? fileName;
    private bool create;
    private bool legacy;

    /// <summary>底层报表，可用于读取文档或调用本机打印。模板与数据请通过 WebReport 注册。</summary>
    public Report Report { get; } = new();

    /// <summary>在加载前开启旧版 Web FRX 兼容模式，恢复旧版默认值、表字典和打印像素取整规则。</summary>
    public bool UseLegacyFrx { get; set; }

    /// <summary>自定义保存，参数依次为保存请求、按原格式生成的模板正文和取消令牌。覆盖文件写回。</summary>
    /// <remarks>回调可能在打开请求结束后执行。请通过保存请求的 RequestServices 获取服务，避免捕获控制器、报表或业务数据。</remarks>
    public Func<HttpContext, string, CancellationToken, Task>? SaveAsync { get; set; }

    /// <summary>打开已有文件。默认保存到业务方指定的同一路径。</summary>
    /// <param name="path">服务端授权的文件路径，不应直接接受客户端输入。</param>
    /// <param name="token">取消加载。</param>
    /// <returns>完成加载的任务。</returns>
    public Task LoadAsync(string path, CancellationToken token = default) => LoadFileAsync(path, false, token);

    /// <summary>为设计打开文件。缺失时建立空白草稿，首次保存才创建文件。</summary>
    /// <param name="path">服务端授权的 .json、.xml 或 .frx 文件路径。</param>
    /// <param name="token">取消加载。</param>
    /// <returns>完成打开或新建的任务。</returns>
    public Task LoadOrCreateAsync(string path, CancellationToken token = default) => LoadFileAsync(path, true, token);

    /// <summary>从正文加载。未设置保存回调时仅在浏览器保存。</summary>
    /// <param name="content">模板正文。</param>
    /// <param name="fileName">用于选择格式和下载名称，永远不作为服务端路径。</param>
    /// <param name="token">取消加载。</param>
    /// <returns>完成加载的任务。</returns>
    public async Task LoadContentAsync(string content, string fileName, CancellationToken token = default)
    {
        string name = CheckName(fileName);
        await Report.LoadContentAsync(content, name, TemplateStorage.Options(legacy), token);
        this.fileName = name;
    }

    /// <summary>注册数据集，设计器使用打开时的表快照。请只传允许设计人员查看的数据。</summary>
    /// <param name="data">业务数据集。</param>
    /// <param name="name">模板表引用的前缀。</param>
    /// <param name="enableAllTables">是否启用本次注册的所有表。</param>
    public void RegisterData(DataSet data, string name = "ds", bool enableAllTables = true)
    {
        RequireName();
        Report.RegisterData(data, name, enableAllTables);
        foreach (DataTable table in data.Tables)
            references.Add(name + "." + table.TableName);
    }

    /// <summary>注册 JSON 正文，发现字段并为设计器提供临时样本。</summary>
    /// <param name="name">模板内部数据源名。</param>
    /// <param name="json">允许设计人员查看的 JSON 对象或数组。</param>
    public void RegisterJsonData(string name, string json)
    {
        RequireName();
        Report.RegisterJsonData(name, json, discoverFields: true);
        this.json[name] = json;
    }

    /// <summary>向运行和设计预览传递参数，参数值不写入模板默认值。</summary>
    /// <param name="name">参数完整名称。</param>
    /// <param name="value">允许传给设计人员的标量值。</param>
    public void SetParameter(string name, object? value)
    {
        RequireName();
        Report.SetParameterValue(name, value);
        parameters[name] = value;
    }

    /// <summary>释放本次请求持有的报表。</summary>
    public void Dispose() => Report.Dispose();

    /// <summary>仅在打开文件时遇到路径缺失才允许创建，解析失败不能覆盖原模板。</summary>
    /// <param name="target">服务端目标。</param>
    /// <param name="design">允许新建，旧版 FRX 以本次注册的数据集重建表结构。</param>
    /// <param name="token">取消读取。</param>
    /// <returns>完成加载的任务。</returns>
    private async Task LoadFileAsync(string target, bool design, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string fullPath = Path.GetFullPath(target);
        string name = CheckName(fullPath);
        string? content = null;
        try
        {
            content = await File.ReadAllTextAsync(fullPath, token);
        }
        catch (IOException error) when (design && error is FileNotFoundException or DirectoryNotFoundException)
        {
            token.ThrowIfCancellationRequested();
            Report.CreateDesignerDraft(fullPath);
        }

        if (content is not null)
            await Report.LoadContentAsync(content, name, TemplateStorage.Options(legacy), token);
        if (design && legacy)
        {
            Report.Document.DataSources.Clear();
            Report.Document.DataRelations.Clear();
        }
        fileName = name;
        path = fullPath;
        create = content is null;
    }

    /// <summary>确定本次请求唯一的模板名称和保存格式。</summary>
    /// <param name="target">文件路径或上传名称。</param>
    /// <returns>无目录的文件名。</returns>
    private string CheckName(string target)
    {
        if (fileName is not null) throw new InvalidOperationException("请为每份模板新建一个 WebReport。");
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        string name = Path.GetFileName(target.Replace('\\', '/'));
        var format = TemplateFormatDetector.DetectByFileName(name);
        if (format == TemplateFormat.Auto) throw new ArgumentException("请指定 .json、.xml 或 .frx 文件名。", nameof(target));
        legacy = UseLegacyFrx && format == TemplateFormat.Frx;
        return name;
    }

    /// <summary>要求业务方先加载模板。</summary>
    /// <returns>已加载的文件名。</returns>
    private string RequireName() => fileName ?? throw new InvalidOperationException("请先加载报表模板。");
}

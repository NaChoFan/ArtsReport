using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Serialization;
using Microsoft.AspNetCore.Http;

namespace ArtsReport.AspNetCore.Storage;

/// <summary>保存一份指定格式的模板。仅保留服务端目标、绑定名称和可选回调，不持有请求、数据行或报表。</summary>
/// <param name="name">最初打开的文件名，决定输出格式。</param>
/// <param name="path">服务端授权的绝对路径，正文模式为空。</param>
/// <param name="create">首次提交独占创建。</param>
/// <param name="legacy">兼容旧版 Web FRX 的表字典约定。</param>
/// <param name="references">宿主注册的表引用。</param>
/// <param name="jsonNames">宿主注册的 JSON 源名。</param>
/// <param name="save">业务保存回调，优先于直接文件写回。</param>
internal sealed class TemplateStorage(string name, string? path, bool create, bool legacy,
    IReadOnlySet<string> references, HashSet<string> jsonNames, Func<HttpContext, string, CancellationToken, Task>? save)
{
    private bool createOnly = create;

    /// <summary>构造加载及回读共用的严格解析选项。</summary>
    /// <param name="legacy">是否恢复旧 Web FRX 默认值。</param>
    /// <returns>每次解析独享的加载选项。</returns>
    internal static ReportLoadOptions Options(bool legacy) => new()
    {
        RejectUnsupportedContent = true,
        RestoreNativeWebDefaults = legacy
    };

    /// <summary>仅允许使用宿主注册的表和 JSON，不从用户编辑的模板读取外部数据。</summary>
    /// <param name="document">当前业务文档或保存候选。</param>
    /// <param name="tables">允许的表引用。</param>
    /// <param name="names">允许的 JSON 源内部名。</param>
    /// <exception cref="InvalidDataException">存在未绑定或外部数据源。</exception>
    internal static void ValidateSources(ReportDocument document, IReadOnlySet<string> tables, ICollection<string> names)
    {
        foreach (var source in document.DataSources.Where(source => source.Enabled))
        {
            if (source.Kind is ReportDataSourceKind.Object or ReportDataSourceKind.Json && names.Contains(source.Name))
                continue;
            if (source.Kind == ReportDataSourceKind.Object && source.ReferenceName is string reference && tables.Contains(reference))
                continue;
            throw new InvalidDataException($"未提供数据源 {source.Name}。");
        }
    }

    /// <summary>仅接收模板模型，先序列化并严格回读，再通过业务回调或原子文件替换提交。</summary>
    /// <param name="context">保存时的请求和身份。</param>
    /// <param name="model">设计器提交的 JSON 模板。</param>
    /// <param name="token">提交前允许取消。</param>
    /// <returns>保存完成的任务。</returns>
    internal async Task SaveAsync(HttpContext context, string model, CancellationToken token)
    {
        using var report = new Report();
        await report.LoadContentAsync(model, "report.artsreport.json", token);
        ValidateSources(report.Document, references, jsonNames);
        string content = await report.SaveToStringAsync(name, token);
        if (legacy) content = RestoreTableDictionary(content);
        await report.LoadContentAsync(content, name, Options(legacy), token);
        ValidateSources(report.Document, references, jsonNames);
        if (save is not null)
        {
            await save(context, content, token);
            return;
        }

        if (path is null) throw new InvalidOperationException("未设置保存位置。");
        token.ThrowIfCancellationRequested();
        if (createOnly) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await Report.WriteFileAtomicallyAsync(path, Encoding.UTF8.GetBytes(content), token,
            createOnly ? static (temporary, destination) => File.Move(temporary, destination) : null);
        createOnly = false;
    }

    /// <summary>旧版 Web FRX 的已注册 DataSet 表须以 TableDataSource 写回。</summary>
    /// <param name="content">引擎输出的 FRX。</param>
    /// <returns>保留表引用和启用状态的 XML。</returns>
    private string RestoreTableDictionary(string content)
    {
        var xml = XElement.Parse(content, LoadOptions.PreserveWhitespace);
        foreach (var source in xml.Elements("Dictionary").Elements("BusinessObjectDataSource"))
        {
            if ((string?)source.Attribute("ReferenceName") is not string reference || !references.Contains(reference))
                continue;
            source.Name = "TableDataSource";
            source.SetAttributeValue("Enabled", (bool?)source.Attribute("Enabled") ?? true);
            source.SetAttributeValue("DataType", "System.Int32");
        }
        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + xml.ToString(SaveOptions.DisableFormatting);
    }
}

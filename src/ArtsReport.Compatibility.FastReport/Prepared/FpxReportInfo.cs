using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>准备结果的不可变报表信息快照，与当前可编辑模板独立；日期/版本仅作不透明原文，不解析、执行或装载类型。</summary>
public sealed record FpxReportInfo
{
    /// <summary>准备结果标题，缺失时为空，不从当前模板补写。</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>本批准备时记录的模板默认打印机。仅供本地提交使用，不写入 FPX 或导出文件，加载 FPX 时为空。</summary>
    public string? DefaultPrinterName { get; init; }
    /// <summary>作者；null表示未声明，空字符串保留显式清空。</summary>
    public string? Author { get; init; }
    /// <summary>报表说明，可映射为导出文档主题。</summary>
    public string? Description { get; init; }
    /// <summary>创建日期原文，不按当前文化转换，不作为PDF时间戳自动解释。</summary>
    public string? Created { get; init; }
    /// <summary>修改日期原文，保存不自动刷新，以免伪造原批次历史。</summary>
    public string? Modified { get; init; }
    /// <summary>原生成器版本原文，不等同应用程序名称或程序集身份。</summary>
    public string? CreatorVersion { get; init; }
    /// <summary>已有产品报表模型的关键字，对应ReportInfo.Keywords；不承诺商业FPX全部字段。</summary>
    public string? Keywords { get; init; }
    /// <summary>已有产品报表模型的创建应用名称，对应ReportInfo.Creator，不用CreatorVersion冒充。</summary>
    public string? Creator { get; init; }

    /// <summary>显式字段白名单，不按ReportInfo前缀放行未知内容或外部命名空间。</summary>
    internal static bool IsMappedAttribute(XName name) => name.Namespace == XNamespace.None && name.LocalName is
        "ReportInfo.Name" or "ReportInfo.Author" or "ReportInfo.Description" or "ReportInfo.Created" or
        "ReportInfo.Modified" or "ReportInfo.CreatorVersion" or "ReportInfo.Keywords" or "ReportInfo.Creator";

    /// <summary>从已通过结构/字节预算的XML复制字符串，保留null/空值与日期原文，不保留可变XML引用。</summary>
    internal static FpxReportInfo Read(XElement root) => new()
    {
        Name = (string?)root.Attribute("ReportInfo.Name") ?? string.Empty,
        Author = (string?)root.Attribute("ReportInfo.Author"), Description = (string?)root.Attribute("ReportInfo.Description"),
        Created = (string?)root.Attribute("ReportInfo.Created"), Modified = (string?)root.Attribute("ReportInfo.Modified"),
        CreatorVersion = (string?)root.Attribute("ReportInfo.CreatorVersion"),
        Keywords = (string?)root.Attribute("ReportInfo.Keywords"), Creator = (string?)root.Attribute("ReportInfo.Creator"),
    };

    /// <summary>复用当前写出预算逐属性计数；XAttribute负责转义，不能拼接为可执行XML正文。</summary>
    internal void WriteAttributes(XElement root, FpxReadBudget budget)
    {
        (string Name, string? Value)[] attributes =
        [ ("Author", Author), ("Description", Description), ("Created", Created), ("Modified", Modified),
          ("CreatorVersion", CreatorVersion), ("Keywords", Keywords), ("Creator", Creator) ];
        foreach (var attribute in attributes)
        {
            if (attribute.Value is null) continue;
            string name = "ReportInfo." + attribute.Name;
            budget.InputNode(1); budget.Characters((long)name.Length + attribute.Value.Length);
            root.Add(new XAttribute(name, attribute.Value));
        }
    }
}

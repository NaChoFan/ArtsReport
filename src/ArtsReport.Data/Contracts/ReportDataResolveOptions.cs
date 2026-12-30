using ArtsReport.Core;
using System.Data.Common;

namespace ArtsReport.Data;

/// <summary>
/// 表示报表数据源解析选项。
/// </summary>
public sealed class ReportDataResolveOptions
{
    /// <summary>本次解析的缺列校验策略。默认检查声明式汇总直接使用的输入列。</summary>
    public ReportBindingMode BindingMode { get; set; }

    /// <summary>按数据源内部名显式指定每行必须提供的直接输入列。三种模式均检查，不限制列的显式空值。</summary>
    public Dictionary<string, string[]> RequiredFields { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取或设置运行时报表参数集合。
    /// </summary>
    public ReportParameterBag Parameters { get; set; } = new();

    /// <summary>获取统一解析前宿主显式传入的参数。受控查询仅允许这些值，不接受模板默认值代替访问条件。</summary>
    internal ReportParameterBag? HostParameters { get; init; }

    /// <summary>
    /// 获取或设置宿主显式对象数据集合，键为模板数据源名称；优先于模板源种类，不执行原SQL或读取原文件。与同名InlineJsonSources互斥，禁用的数据源仍不解析。
    /// </summary>
    public Dictionary<string, object?> ObjectSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>将多个模板源绑定到同一批次提供者。仅校验名称，不读取业务行；整组预检成功才修改绑定。</summary>
    /// <param name="names">非空且忽略大小写不重复的源名称；禁用源解析时仍跳过。</param>
    /// <param name="batch">每次Resolve重新物化的提供者；同一实例的启用成员共用一次调用。</param>
    /// <remarks>不删除同名JSON绑定；与SetObjectSource一致，双绑定在统一解析入口明确拒绝，不回退模板SQL。</remarks>
    public void SetObjectBatch(IEnumerable<string> names, IReportObjectDataBatch batch)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(batch);
        string[] members = names.ToArray();
        if (members.Length == 0) throw new ArgumentException("对象批次至少需要一个数据源名称。", nameof(names));
        HashSet<string> unique = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in members)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (!unique.Add(name)) throw new ArgumentException("对象批次数据源名称不能大小写重复。", nameof(names));
        }
        foreach (string name in members) ObjectSources[name] = batch;
    }

    /// <summary>
    /// 获取或设置按数据源名称绑定的运行时JSON正文。命中时仅解析正文，绝不把内容当作文件路径；
    /// 空白、非法JSON或误传路径会失败，不回退到模板Source。显式绑定可覆盖原源种类，不修改模板定义；原Json源保留Query，跨种类不沿用原查询。
    /// 未绑定的可信模板Json源仍可沿用Source的文件/内联兼容规则，宿主须自行控制模板权限。
    /// </summary>
    public Dictionary<string, string> InlineJsonSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取或设置按数据源名称绑定的运行时 CSV 正文。命中时仅解析正文，不把内容当作文件路径。
    /// </summary>
    public Dictionary<string, string> InlineCsvSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取或设置按数据源名称绑定的运行时 XML 正文。命中时仅解析正文，不把内容当作文件路径。
    /// </summary>
    public Dictionary<string, string> InlineXmlSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取或设置受宿主控制的 REST 请求执行委托。设置后优先于 <see cref="HttpClient"/>，便于鉴权注入与离线测试。
    /// </summary>
    public Func<RestDataRequest, CancellationToken, Task<string>>? SendRestRequest { get; set; }

    /// <summary>
    /// 获取或设置宿主显式授权的 REST HTTP 客户端；未设置 <see cref="SendRestRequest"/> 时使用。
    /// </summary>
    public HttpClient? HttpClient { get; set; }

    /// <summary>
    /// 获取或设置 REST 连接基地址覆盖；为空时由数据连接字符串提供。
    /// </summary>
    public string? RestBaseAddress { get; set; }

    /// <summary>
    /// 注册强类型对象序列及显式字段投影。投影在解析时逐行执行，不反射业务类型，适用于Native AOT；
    /// 字段会复制到独立数据行，后续计算字段不会改写宿主字典。调用前不枚举源，也不全局缓存数据。
    /// </summary>
    /// <typeparam name="T">业务行类型。</typeparam>
    /// <param name="name">模板中的对象数据源名称。</param>
    /// <param name="source">业务数据序列。</param>
    /// <param name="project">返回字段字典的投影；不得返回null，可显式包含值为null的字段。</param>
    public void SetObjectSource<T>(string name, IEnumerable<T> source, Func<T, IDictionary<string, object?>> project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(project);
        ObjectSources[name] = source.Select(item => project(item)
            ?? throw new ReportDataSourceException($"对象数据源{name}的字段投影返回了null，请返回有效字段字典。"));
    }

    /// <summary>
    /// 获取或设置 SQL 连接创建函数。宿主可根据数据源定义返回具体数据库连接。
    /// </summary>
    public Func<ReportDataSource, DbConnection>? CreateDbConnection { get; set; }

    /// <summary>获取或设置受宿主控制的查询参数表达式求值器；未设置时仅接受 Parameters 参数引用。</summary>
    public Func<string, ReportParameterBag, object?>? EvaluateParameterExpression { get; set; }

    /// <summary>获取或设置宿主命令超时秒数覆盖；为空时使用模板连接配置或 Provider 默认值，零表示不限制。</summary>
    public int? CommandTimeout { get; set; }

    /// <summary>获取或设置连接 Provider 名称覆盖；用于解释 FRX 查询参数的原始整数类型编码。</summary>
    public string? ConnectionProvider { get; set; }
}

using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>宿主明确提供的临时预览数据，不属于模板；只接受JSON正文，不自动读取业务对象、文件或数据库。</summary>
public sealed class ReportPreviewData
{
    /// <summary>为单表授权样本生成标准预览信封。先验证完整正文，防止附加属性混入其他表或参数。</summary>
    /// <param name="name">唯一启用数据源的内部名称。</param>
    /// <param name="json">宿主允许设计人员查看的 JSON 对象或数组。</param>
    /// <returns>保持数字原文的版本一信封，后续仍使用统一协议校验。</returns>
    internal static string SingleTable(string name, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxContentBytes || Encoding.UTF8.GetByteCount(json) > MaxContentBytes)
            throw new ReportDataSourceException("预览会话数据超过1MiB上限。");
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            return "{\"version\":1,\"dataSources\":{\"" + JsonEncodedText.Encode(name) + "\":" +
                document.RootElement.GetRawText() + "}}";
        }
        catch (JsonException)
        {
            throw new ReportDataSourceException("预览样本必须是有效的 JSON 正文。");
        }
    }

    /// <summary>桌面宿主构造快照与设计器接收信封共用的 UTF-8 字节上限。</summary>
    internal const int MaxContentBytes = 1024 * 1024;
    /// <summary>宿主传入的每个数组允许的最大记录数。</summary>
    internal const int MaxRows = 1000;
    /// <summary>单次预览允许的最大数据源数量。</summary>
    internal const int MaxSources = 32;

    private readonly string _parameterJson;
    private readonly string[] _parameterNames;

    private ReportPreviewData(Dictionary<string, string> sources, string parameterJson, string[] parameterNames)
    {
        DataSources = new ReadOnlyDictionary<string, string>(sources);
        _parameterJson = parameterJson;
        _parameterNames = parameterNames;
    }

    /// <summary>获取按内部源名存储的JSON正文，只读视图不允许调用方删掉绑定后回退外部源。</summary>
    public IReadOnlyDictionary<string, string> DataSources { get; }

    /// <summary>只覆盖本次查询已声明且获准使用的参数，保留显式空值和数字原文，类型转换交给 SQL 绑定器。</summary>
    /// <param name="values">按报表参数名索引的本次试运行默认值，不修改报表定义。</param>
    /// <param name="allowed">提供快照时该查询已经引用的参数名，不含其他预览字段或参数。</param>
    internal void ApplySqlParameterOverrides(Dictionary<string, object?> values, IReadOnlySet<string> allowed)
    {
        if (_parameterNames.Length == 0 || allowed.Count == 0) return;
        using JsonDocument json = JsonDocument.Parse(_parameterJson);
        foreach (JsonProperty property in json.RootElement.EnumerateObject())
        {
            if (!values.ContainsKey(property.Name) || !allowed.Contains(property.Name)) continue;
            values[property.Name] = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString();
        }
    }

    /// <summary>验证版本1信封并创建独立只读快照；失败不修改模板或运行绑定。</summary>
    /// <param name="report">当前报告的源/参数架构，不读取业务行。</param>
    /// <param name="content">含version、dataSources和可选parameters的JSON信封，UTF8最多1MiB。</param>
    /// <returns>仅在宿主明确持有期间使用的预览数据；不得写入模板、日志或草稿。</returns>
    public static ReportPreviewData Parse(ReportDocument report, string content)
        => ParseEnvelope(report, content, MaxRows);

    /// <summary>解析由用户在本机文件选择器明确选择的预览记录。只扩大各表顶层的记录数，嵌套数组及总字节上限不变。</summary>
    /// <param name="report">当前报表的数据字典。</param>
    /// <param name="content">用户已确认用于测试的文件正文，最多 1 MiB。</param>
    /// <returns>校验通过的临时数据，不保留文件路径。</returns>
    public static ReportPreviewData ParseLocalFile(ReportDocument report, string content)
        => ParseEnvelope(report, content, 4096);

    private static ReportPreviewData ParseEnvelope(ReportDocument report, string content, int rowLimit)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxContentBytes || Encoding.UTF8.GetByteCount(content) > MaxContentBytes)
            throw new ReportDataSourceException("预览会话数据超过1MiB上限。");
        try
        {
            using JsonDocument json = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 32 });
            JsonElement root = json.RootElement;
            RequireObject(root);
            var properties = ReadProperties(root);
            if (properties.Keys.Any(name => name is not ("version" or "dataSources" or "parameters")) ||
                !properties.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int number) || number != 1 || !properties.TryGetValue("dataSources", out var sourceObject))
                throw new ReportDataSourceException("预览会话信封版本或字段无效。");
            RequireObject(sourceObject);
            var sourceProperties = ReadProperties(sourceObject);
            if (sourceProperties.Count > MaxSources) throw new ReportDataSourceException($"预览会话最多提供{MaxSources}个数据源。");
            Dictionary<string, string> sources = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in sourceProperties)
            {
                if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                    throw new ReportDataSourceException("预览数据源必须为JSON对象或数组，不能提供文件路径或接口地址。");
                ValidateArrays(value, rowLimit);
                sources.Add(name, value.GetRawText());
            }
            JsonElement parameters = properties.GetValueOrDefault("parameters");
            var parameterProperties = parameters.ValueKind == JsonValueKind.Undefined ? new Dictionary<string, JsonElement>() : ReadProperties(parameters);
            if (parameterProperties.Count > 256 || parameterProperties.Values.Any(value => value.ValueKind is JsonValueKind.Array or JsonValueKind.Object))
                throw new ReportDataSourceException("预览参数最多256项，且必须是标量或null。");
            ReportPreviewData result = new(sources, parameters.ValueKind == JsonValueKind.Undefined ? "{}" : parameters.GetRawText(), parameterProperties.Keys.ToArray());
            result.ValidateBindings(report);
            return result;
        }
        catch (JsonException)
        {
            // 不附带原始正文或解析器片段，避免宿主把错误对象完整写日志时泄漏业务值。
            throw new ReportDataSourceException("预览会话JSON格式无效或超过32层深度。");
        }
    }

    /// <summary>用本快照完整覆盖所有启用源并调用正式解析；缺绑定明确失败，绝不回退模板SQL/Source或宿主对象。</summary>
    /// <param name="report">调用方确认属于当前会话的报告；每次重新校验源及参数架构。</param>
    /// <param name="cancellationToken">解析阶段取消令牌。</param>
    /// <returns>独立上下文；参数遵循模板默认值与显式标量覆盖规则。</returns>
    public async Task<ReportExecutionContext> ResolveAsync(ReportDocument report, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateBindings(report);
        ReportDataResolveOptions options = new();
        foreach (var (name, body) in DataSources) options.InlineJsonSources.Add(name, body);
        if (_parameterNames.Length > 0)
        {
            var definitions = ReportParameterTree.Enumerate(report.Parameters).ToDictionary(entry => entry.FullName, entry => entry.Parameter, StringComparer.OrdinalIgnoreCase);
            ReportDataSource parameterSource = new() { Name = "__preview_parameters", Kind = ReportDataSourceKind.Json,
                Fields = _parameterNames.Select(name => new ReportDataField { Name = name, DataType = definitions[name].DataType }).ToList() };
            ReportDataResolveOptions parameterOptions = new();
            parameterOptions.InlineJsonSources[parameterSource.Name] = _parameterJson;
            var table = await new JsonDataSourceResolver().ResolveAsync(parameterSource, parameterOptions, cancellationToken).ConfigureAwait(false);
            foreach (string name in _parameterNames) options.Parameters.Set(name, table.Rows[0].Get(name));
        }
        return await new ReportDataService().ResolveAsync(report, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>启用源必须全部有显式数据，未声明/禁用/重名源均拒绝；不自动启用或猜测显示别名。</summary>
    private void ValidateBindings(ReportDocument report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.DataSources.GroupBy(source => source.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new ReportDataSourceException("报告存在重复内部源名，不能接收预览会话数据。");
        foreach (string name in DataSources.Keys)
            if (!report.DataSources.Any(source => source.Enabled && string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ReportDataSourceException($"预览数据源 {name} 不存在或已禁用。");
        foreach (var source in report.DataSources.Where(source => source.Enabled))
            if (!DataSources.ContainsKey(source.Name))
                throw new ReportDataSourceException($"启用源 {source.Name} 缺少预览会话数据，已阻止回退模板来源。");
        var parameterNames = ReportParameterTree.Enumerate(report.Parameters).Select(entry => entry.FullName).ToArray();
        if (parameterNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != parameterNames.Length ||
            _parameterNames.Any(name => !parameterNames.Contains(name, StringComparer.OrdinalIgnoreCase)))
            throw new ReportDataSourceException("预览参数未定义或存在大小写歧义。");
    }

    /// <summary>信封属性忽略大小写查重，但协议字段名严格，避免同一输入被两端不同解释。</summary>
    private static Dictionary<string, JsonElement> ReadProperties(JsonElement element)
    {
        RequireObject(element);
        Dictionary<string, JsonElement> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
            if (string.IsNullOrWhiteSpace(property.Name) || !result.TryAdd(property.Name, property.Value))
                throw new ReportDataSourceException("预览会话存在空名称或大小写重复属性。");
        return result;
    }

    private static void RequireObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new ReportDataSourceException("预览会话及其映射必须为JSON对象。");
    }

    /// <summary>限制所有嵌套数组长度，避免Query包装绕过单源记录上限；类型/重复字段仍由正式解析器处理。</summary>
    private static void ValidateArrays(JsonElement element, int limit = MaxRows)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > limit) throw new ReportDataSourceException($"预览数据的当前数组最多{limit}项。");
            foreach (var item in element.EnumerateArray()) ValidateArrays(item);
        }
        else if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject()) ValidateArrays(property.Value);
    }
}

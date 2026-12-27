using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Viewer.Web.Interactive;

/// <summary>将宿主明确允许的报表参数与同页 POST 表单双向绑定，复用核心层的树形参数和类型规则。</summary>
internal static class WebParameterForm
{
    private const string Prefix = "ar-param.";

    /// <summary>在工具栏副本中按模板顺序填充字段，未选中参数时连同表单一起移除。</summary>
    /// <param name="panel">声明式工具栏中的参数面板，仅修改本次预览的实例。</param>
    /// <param name="report">本次预览使用的报表模板。</param>
    /// <param name="options">有效名称及运行时覆盖值。</param>
    /// <exception cref="InvalidOperationException">配置中出现模板没有声明的字段。</exception>
    internal static void Bind(XElement panel, ReportDocument report, WebReportPreviewOptions options)
    {
        if (options.EditableParameterNames.Count == 0)
        {
            panel.Remove();
            return;
        }

        XElement template = panel.Element("form")!.Element("label")!;
        foreach (var (name, parameter) in Resolve(report, options))
        {
            XElement field = new(template);
            string label = string.IsNullOrWhiteSpace(parameter.DisplayName) ? name : parameter.DisplayName;
            field.Element("span")!.Value = label;
            XElement input = field.Element("input")!;
            input.SetAttributeValue("name", Prefix + name);
            input.SetAttributeValue("title", $"{name} ({parameter.DataType})");
            // 已覆盖为空的值不能回退为模板默认值；通过 XML 属性编码输出，避免拼接用户输入。
            string value = options.ExecutionContext.Parameters.TryGet(name, out var actual)
                ? FormatValue(actual) : parameter.DefaultValue ?? string.Empty;
            input.SetAttributeValue("value", value);
            template.AddBeforeSelf(field);
        }
        template.Remove();
    }

    /// <summary>先完整验证本次提交，再将结果一次写入当前请求使用的参数袋。</summary>
    /// <param name="report">服务端持有的报表定义，不从表单接收类型声明。</param>
    /// <param name="options">宿主提供的可编辑范围和目标运行上下文。</param>
    /// <param name="fields">原始表单字段；其他宿主字段不参与报表参数绑定。</param>
    /// <exception cref="InvalidOperationException">功能未开启或选中字段不存在。</exception>
    /// <exception cref="ArgumentException">报表参数超出范围、重复或缺失。</exception>
    /// <exception cref="FormatException">报表参数类型或输入值无效。</exception>
    internal static void Apply(ReportDocument report, WebReportPreviewOptions options, IEnumerable<KeyValuePair<string, string>> fields)
    {
        if (!options.EnableInteractiveToolbar || options.EditableParameterNames.Count == 0)
            throw new InvalidOperationException("当前报表未启用交互参数表单。");

        var allowed = Resolve(report, options);
        Dictionary<string, string> submitted = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in fields)
        {
            if (!key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
            string name = key[Prefix.Length..];
            if (value is null || !allowed.ContainsKey(name) || !submitted.TryAdd(name, value))
                throw new ArgumentException("提交了未授权、重复或无效的报表参数。", nameof(fields));
        }
        if (submitted.Count != allowed.Count)
            throw new ArgumentException("表单缺少可编辑的报表参数，请重新打开预览。", nameof(fields));

        // 复用同一套不依赖本地区域的类型转换，禁止任意 CLR 类型实例化。
        Dictionary<string, object?> pending = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, parameter) in allowed) pending.Add(name, ParseValue(name, parameter, submitted[name]));

        foreach (var (name, value) in pending) options.ExecutionContext.Parameters.Set(name, value);
    }

    /// <summary>表单与明细命令共用模板标量类型规则。空白输入只对声明为可空的参数转为 null。</summary>
    /// <param name="name">声明的参数完整名称，仅用于定位类型错误。</param>
    /// <param name="parameter">目标报表持有的参数定义。</param>
    /// <param name="text">当前用户输入或布局中已求值的链接值。</param>
    /// <returns>转换后的运行值，不修改模板定义。</returns>
    /// <exception cref="FormatException">无法转换为目标类型时抛出，不附带原始输入值。</exception>
    internal static object? ParseValue(string name, ReportParameter parameter, string text)
    {
        try
        {
            return ReportParameterDefaultValue.Parse(new ReportParameter
            {
                DataType = parameter.DataType,
                DefaultValue = text.Length == 0 && parameter.DataType.TrimEnd().EndsWith('?') ? null : text,
            });
        }
        catch (FormatException error)
        {
            throw new FormatException($"报表参数“{name}”不符合声明的类型、格式或取值范围。", error);
        }
    }

    /// <summary>按完整路径筛选已声明的字段，避免同名子参数越过父级边界。</summary>
    /// <param name="report">可信报表模板。</param>
    /// <param name="options">显式指定的参数完整名称。</param>
    /// <returns>使用模板原始大小写、按路径忽略大小写查找的参数定义。</returns>
    /// <exception cref="InvalidOperationException">名称无效、参数树异常或某个授权字段已移除。</exception>
    private static Dictionary<string, ReportParameter> Resolve(ReportDocument report, WebReportPreviewOptions options)
    {
        var selected = ReportParameterTree.Enumerate(report.Parameters)
            .Where(entry => options.EditableParameterNames.Contains(entry.FullName))
            .ToDictionary(entry => entry.FullName, entry => entry.Parameter, StringComparer.OrdinalIgnoreCase);
        if (selected.Count != options.EditableParameterNames.Count || selected.Keys.Any(name => name.Any(char.IsControl)))
            throw new InvalidOperationException("可编辑参数必须使用模板中有效的参数完整名称。");
        return selected;
    }

    /// <summary>将运行时标量转换为核心层可重新解析的固定格式，保留时间精度和时区。</summary>
    /// <param name="value">本次执行覆盖的参数值，空值显示为空白。</param>
    /// <returns>输入框原文，由调用方统一做属性编码。</returns>
    private static string FormatValue(object? value) => value switch
    {
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
        TimeSpan duration => duration.ToString("c", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}

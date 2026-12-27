using System.IO;

namespace Demo.Examples.Catalog;

/// <summary>
/// 描述一个可阅读、可调参、可运行的报表 API 示例，完整回答“干啥的、传啥参数、有啥效果”三个核心问题。
/// </summary>
public sealed class ExampleDescriptor
{
    /// <summary>
    /// 获取示例的唯一稳定标识符（例如 <c>export-sales</c>、<c>desktop-preview</c>）。
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// 获取示例所属的业务分类。
    /// </summary>
    public required ExampleCategory Category { get; init; }

    /// <summary>
    /// 获取分类的中文显示名称。
    /// </summary>
    public string CategoryDisplayName => ExampleCategoryInfo.GetDisplayName(Category);

    /// <summary>
    /// 获取简明扼要的中文操作标题，让开发人员在导航列表中一眼识别目标场景。
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 获取核心产品 API 调用签名（例如 <c>await report.RenderAsync(RenderFormat.Pdf, token)</c>）。
    /// </summary>
    public required string ApiSignature { get; init; }

    /// <summary>
    /// 获取“这个方法是干啥的”中文说明，概括业务目标与适用场景。
    /// </summary>
    public required string Summary { get; init; }

    /// <summary>
    /// 获取“调用后会有什么效果”的预期说明，明确返回内容、副作用及注意事项。
    /// </summary>
    public required string ExpectedEffect { get; init; }

    /// <summary>
    /// 获取该方法涉及的参数规格清单，按调用顺序排列。
    /// </summary>
    public IReadOnlyList<ExampleParameterSpec> Parameters { get; init; } = [];

    /// <summary>
    /// 获取命令行与离线批量导出使用的默认文件名（例如 <c>matrix.html</c>）；纯交互示例可为空。
    /// </summary>
    public string? DefaultFileName { get; init; }

    /// <summary>
    /// 获取嵌入到当前程序集中的真实编译源码资源名。
    /// </summary>
    public required string SourceResourceName { get; init; }

    /// <summary>
    /// 获取面向开发人员展示的相对源码文件路径（例如 <c>Examples/Export/SalesExport.cs</c>）。
    /// </summary>
    public required string SourceFileDisplayName { get; init; }

    /// <summary>
    /// 获取实际执行该示例的委托；接收来自界面或默认值的参数字典，返回结构化结果。
    /// </summary>
    public required Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<ExampleExecutionResult>> ExecuteAsync { get; init; }

    /// <summary>
    /// 获取可选的自定义源码读取器；未指定时自动从当前程序集的嵌入资源读取完整源文件。
    /// </summary>
    public Func<string>? SourceReader { get; init; }

    /// <summary>
    /// 创建由所有参数默认值组成的初始参数字典。
    /// </summary>
    /// <returns>键为参数名、值为默认值字符串的字典。</returns>
    public Dictionary<string, string> CreateDefaultArguments()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ExampleParameterSpec parameter in Parameters)
        {
            values[parameter.Name] = parameter.DefaultValue;
        }

        return values;
    }

    /// <summary>
    /// 读取与本次编译完全一致的真实 C# 源码文本，杜绝文档代码与实际运行代码脱节。
    /// </summary>
    /// <returns>包含完整注释与调用步骤的 C# 源码正文。</returns>
    /// <exception cref="InvalidOperationException">当嵌入的源码资源缺失时抛出。</exception>
    public string ReadSource()
    {
        if (SourceReader is not null)
        {
            return SourceReader();
        }

        Stream stream = typeof(ExampleDescriptor).Assembly.GetManifestResourceStream(SourceResourceName)
            ?? throw new InvalidOperationException($"未找到嵌入的示例源码资源：{SourceResourceName}。");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// 按默认参数运行示例，并将生成的字节文件写入指定目录（用于命令行与桌面快速生成产物）。
    /// </summary>
    /// <param name="directory">目标输出目录，不存在时自动创建。</param>
    /// <param name="arguments">可选覆盖参数；为空时使用默认值。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含实际写入路径的完整执行结果。</returns>
    /// <exception cref="InvalidDataException">当示例未产生可保存内容时抛出。</exception>
    public async Task<ExampleExecutionResult> RunAndSaveAsync(
        string directory,
        IReadOnlyDictionary<string, string>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        IReadOnlyDictionary<string, string> effectiveArguments = arguments ?? CreateDefaultArguments();
        ExampleExecutionResult result = await ExecuteAsync(effectiveArguments, cancellationToken).ConfigureAwait(false);

        if (result.OutputBytes is null || result.OutputBytes.Length == 0)
        {
            return result;
        }

        string fileName = result.OutputFileName
            ?? DefaultFileName
            ?? throw new InvalidDataException($"示例“{Title}”未声明输出文件名。");

        Directory.CreateDirectory(directory);
        string outputPath = Path.Combine(directory, fileName);
        await File.WriteAllBytesAsync(outputPath, result.OutputBytes, cancellationToken).ConfigureAwait(false);

        return new ExampleExecutionResult
        {
            Summary = result.Summary,
            DetailLog = string.IsNullOrWhiteSpace(result.DetailLog)
                ? $"文件已保存至：{outputPath}"
                : $"{result.DetailLog}\n\n文件已保存至：{outputPath}",
            OutputFileName = fileName,
            ContentType = result.ContentType,
            OutputBytes = result.OutputBytes,
            SavedFilePath = outputPath,
            HtmlPreview = result.HtmlPreview,
            IsInteractiveViewer = result.IsInteractiveViewer
        };
    }

    /// <summary>
    /// 判断当前示例是否匹配指定的搜索关键词（匹配标题、分类、API 签名、用途与文件名）。
    /// </summary>
    /// <param name="keyword">用户输入的筛选词；为空时视为全部匹配。</param>
    /// <returns>匹配时返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
    public bool MatchesKeyword(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return true;
        }

        string trimmed = keyword.Trim();
        return Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || CategoryDisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || ApiSignature.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || Summary.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || ExpectedEffect.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || SourceFileDisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || (DefaultFileName?.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>
    /// 返回适合调试或简单列表显示的标题文本。
    /// </summary>
    /// <returns>带分类前缀的示例标题。</returns>
    public override string ToString()
    {
        return $"[{CategoryDisplayName}] {Title}";
    }
}

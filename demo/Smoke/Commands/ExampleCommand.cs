using Demo.Examples.Catalog;

namespace Demo.Smoke.Commands;

/// <summary>
/// 处理 <c>Demo.Smoke</c> 的命令行参数，支持列出示例、按文件名/ID 单独运行或批量生成全部离线产物与 HTML 目录页。
/// </summary>
internal static class ExampleCommand
{
    /// <summary>
    /// 执行命令行指令：支持 <c>list</c>、<c>all</c> 或单个示例文件名/ID（例如 <c>matrix.html</c>）。
    /// </summary>
    /// <param name="args">命令行参数数组。</param>
    /// <returns>全部成功返回 0，运行失败返回 1，参数无效返回 2。</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is ["list"])
        {
            PrintExampleList();
            return 0;
        }

        List<ExampleDescriptor> selected = ResolveSelectedExamples(args);
        if (selected.Count == 0)
        {
            Console.Error.WriteLine("未找到匹配的示例。请运行 `list` 查看可用文件名与示例 ID，或运行 `all` 批量生成。");
            return 2;
        }

        string outputDirectory = Path.GetFullPath(Path.Combine("output", $"examples-{Guid.NewGuid():N}"));
        int failures = 0;

        foreach (ExampleDescriptor example in selected)
        {
            try
            {
                ExampleExecutionResult result = await example
                    .RunAndSaveAsync(outputDirectory, cancellationToken: CancellationToken.None)
                    .ConfigureAwait(false);

                Console.WriteLine($"[成功] [{example.CategoryDisplayName}] {example.Title} → {result.SavedFilePath}");
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine($"[失败] [{example.CategoryDisplayName}] {example.Title}：{error.Message}");
            }
        }

        Console.WriteLine($"执行完成：成功 {selected.Count - failures} 项，失败 {failures} 项。");

        if (failures == 0 && args is ["all"])
        {
            string indexPath = await ExampleIndex.WriteAsync(outputDirectory, selected).ConfigureAwait(false);
            Console.WriteLine($"离线交互式示例目录已生成：{indexPath}");
        }

        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// 按分类打印所有可用示例的输出文件名、ID、标题及对应源码文件，便于开发人员快速检索。
    /// </summary>
    private static void PrintExampleList()
    {
        foreach (IGrouping<ExampleCategory, ExampleDescriptor> group in ExampleCatalog.AllCliExamples.GroupBy(item => item.Category))
        {
            Console.WriteLine();
            Console.WriteLine($"=== {ExampleCategoryInfo.GetDisplayName(group.Key)} ===");
            foreach (ExampleDescriptor item in group)
            {
                string fileName = item.DefaultFileName ?? item.Id;
                Console.WriteLine($"  {fileName,-28} {item.Title}  ({item.SourceFileDisplayName})");
            }
        }
    }

    /// <summary>
    /// 根据命令行参数解析待运行的示例集合。
    /// </summary>
    /// <param name="args">命令行参数。</param>
    /// <returns>匹配到的示例描述符列表。</returns>
    private static List<ExampleDescriptor> ResolveSelectedExamples(string[] args)
    {
        if (args is ["all"])
        {
            return [.. ExampleCatalog.AllCliExamples];
        }

        if (args.Length == 1 && ExampleCatalog.FindCliExample(args[0]) is { } single)
        {
            return [single];
        }

        return [];
    }
}

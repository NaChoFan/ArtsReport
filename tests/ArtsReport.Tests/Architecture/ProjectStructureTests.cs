using ArtsReport.Tests.Fixtures;

namespace ArtsReport.Tests.Architecture;

/// <summary>检查仓库内各 C# 项目的源码布局，包含未加入解决方案的独立示例和工具。</summary>
public sealed class ProjectStructureTests
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "output", "tmp", "TestResults", "node_modules", "packages"
    };

    /// <summary>项目根目录只保留入口、应用启动和程序集配置，功能实现须按职责放入子目录。</summary>
    [Fact]
    public void ProjectRootsContainOnlyStartupAndConfigurationFiles()
    {
        var repository = new DirectoryInfo(RepositoryPaths.SourceRoot());
        var projects = FindProjectRoots(repository).ToArray();
        Assert.NotEmpty(projects);

        var misplaced = projects.Prepend(repository)
            .SelectMany(project => project.EnumerateFiles("*.cs"))
            .Where(file => !IsRootFile(file.Name))
            .Select(file => Path.GetRelativePath(repository.FullName, file.FullName))
            .Order(StringComparer.Ordinal);
        Assert.Empty(misplaced);
    }

    /// <summary>按项目文件定位源码目录，跳过构建产物、外部依赖及目录链接。</summary>
    /// <param name="directory">本次检查的仓库目录或其子目录。</param>
    /// <returns>当前目录及其后代中直接包含 C# 项目文件的目录。</returns>
    private static IEnumerable<DirectoryInfo> FindProjectRoots(DirectoryInfo directory)
    {
        if (directory.EnumerateFiles("*.csproj").Any())
            yield return directory;

        // 在递归前跳过生成目录和目录链接，避免进入产物中的项目副本或链接到仓库外部。
        foreach (var child in directory.EnumerateDirectories())
        {
            if (child.Name.StartsWith('.') || IgnoredDirectories.Contains(child.Name) ||
                child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                continue;

            foreach (var project in FindProjectRoots(child))
                yield return project;
        }
    }

    /// <summary>检查文件名是否属于根目录允许的启动文件、配置文件或编译器生成文件。</summary>
    /// <param name="name">不含目录的 C# 文件名。</param>
    /// <returns>该文件可以保留在根目录时返回 <see langword="true"/>。</returns>
    private static bool IsRootFile(string name) =>
        name is "Program.cs" or "App.cs" or "App.axaml.cs" or "App.xaml.cs"
            or "AssemblyInfo.cs" or "GlobalUsings.cs" or "ApplicationTypeForwarders.cs"
        || name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
}

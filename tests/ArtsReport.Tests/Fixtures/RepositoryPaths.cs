using System.Runtime.CompilerServices;

namespace ArtsReport.Tests.Fixtures;

/// <summary>为源码结构和设计器资源测试定位仓库，独立于运行目录和测试文件所属的功能层级。</summary>
internal static class RepositoryPaths
{
    /// <summary>只从调用文件向上定位本项目的解决方案，避免误取其他检出目录中的旧版资源。</summary>
    /// <param name="sourceFile">编译器提供的测试文件路径，不使用当前工作目录或产物路径推断。</param>
    /// <returns>包含 ArtsReport 解决方案文件的仓库绝对路径。</returns>
    /// <exception cref="DirectoryNotFoundException">编译来源不是可定位的绝对路径，或祖先目录里没有本项目的解决方案。</exception>
    internal static string SourceRoot([CallerFilePath] string sourceFile = "")
    {
        if (Path.IsPathFullyQualified(sourceFile))
        {
            for (var directory = Directory.GetParent(sourceFile); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "ArtsReport.slnx")))
                    return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("找不到本次测试编译来源的仓库，无法核对当前源码或资源。");
    }
}

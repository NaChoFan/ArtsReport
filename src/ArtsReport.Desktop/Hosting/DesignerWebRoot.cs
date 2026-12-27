using Microsoft.Extensions.FileProviders;

namespace ArtsReport.Desktop.Hosting;

/// <summary>描述发布目录或源码目录与框架目录组成的只读设计器资源根。</summary>
internal sealed class DesignerWebRoot
{
    private DesignerWebRoot(string description, IReadOnlyList<string> roots)
    {
        Description = description;
        Roots = roots;
    }

    /// <summary>获取诊断信息中显示的设计器资源路径。</summary>
    public string Description { get; }

    /// <summary>获取按查找优先级排列的静态资源根目录。</summary>
    public IReadOnlyList<string> Roots { get; }

    /// <summary>指示当前配置是否找到了可供访问的资源目录。</summary>
    public bool Exists => Roots.Count > 0;

    /// <summary>从含有全部设计器资源的发布目录创建资源根。</summary>
    /// <param name="root">发布后的静态资源目录。</param>
    /// <returns>仅查找发布目录的资源根。</returns>
    public static DesignerWebRoot CreateSingle(string root)
    {
        return new DesignerWebRoot(root, [root]);
    }

    /// <summary>将开发源码和生成的框架文件组合为同一个静态站点。</summary>
    /// <param name="sourceRoot">优先查找的设计器源码目录。</param>
    /// <param name="frameworkRoot">包含框架文件的构建目录。</param>
    /// <returns>按源码、构建目录的顺序查找的资源根。</returns>
    public static DesignerWebRoot CreateComposite(string sourceRoot, string frameworkRoot)
    {
        return new DesignerWebRoot($"{sourceRoot}; {frameworkRoot}", [sourceRoot, frameworkRoot]);
    }

    /// <summary>记录未找到设计器资源时的诊断信息。</summary>
    /// <param name="description">待排查的路径或错误说明。</param>
    /// <returns>不含任何可访问目录的资源根。</returns>
    public static DesignerWebRoot CreateMissing(string description)
    {
        return new DesignerWebRoot(description, []);
    }

    /// <summary>为静态文件中间件创建只读的资源访问入口。</summary>
    /// <returns>按根目录顺序查找文件的提供程序。</returns>
    public IFileProvider CreateFileProvider()
    {
        if (Roots.Count == 1)
        {
            return new PhysicalFileProvider(Roots[0]);
        }

        return new CompositeFileProvider(Roots.Select(root => new PhysicalFileProvider(root)));
    }
}

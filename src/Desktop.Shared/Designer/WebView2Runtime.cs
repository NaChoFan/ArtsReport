using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace ArtsReport.Desktop.Shared.Designer;

// 直接引用DLL时应用deps不会登记NuGet的native资产，产品须明确定位已部署加载器。
internal static class WebView2Runtime
{
    private static readonly object Gate = new();
    private static bool _configured;

    /// <summary>优先使用直接引用 DLL 时的分架构原生目录，按 RID 发布时也接受运行目录内的加载器。</summary>
    internal static string LoaderDirectory => ResolveLoaderDirectory(AppContext.BaseDirectory);

    /// <summary>按当前进程架构在指定产品目录内定位加载器，不装载 DLL 或更改进程搜索路径。</summary>
    /// <param name="root">产品应用根目录，运行时仅使用 AppContext.BaseDirectory。</param>
    /// <returns>可用的加载目录。若两个位置均缺失，返回用于报错的标准分架构路径。</returns>
    internal static string ResolveLoaderDirectory(string root)
    {
        string architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.X86 => "win-x86",
            Architecture.Arm64 => "win-arm64",
            _ => throw new PlatformNotSupportedException("当前进程架构不支持产品WebView2设计器。"),
        };
        string directory = Path.Combine(root, "runtimes", architecture, "native");
        // 仅在程序部署根目录中查找 RID 发布的平铺文件，不依赖工作目录或 PATH。
        if (!File.Exists(Path.Combine(directory, "WebView2Loader.dll")) &&
            File.Exists(Path.Combine(root, "WebView2Loader.dll")))
            return root;
        return directory;
    }

    /// <summary>进程内只设置一次 WebView2 加载器目录，保留宿主已完成的初始化。</summary>
    /// <exception cref="FileNotFoundException">两种受信任部署位置均没有加载器。</exception>
    internal static void ConfigureLoader()
    {
        lock (Gate)
        {
            if (_configured) return;
            string directory = LoaderDirectory;
            if (!File.Exists(Path.Combine(directory, "WebView2Loader.dll")))
                throw new FileNotFoundException("程序目录和对应架构的 runtimes 目录均缺少 WebView2 加载器。", Path.Combine(directory, "WebView2Loader.dll"));
            try { CoreWebView2Environment.SetLoaderDllFolderPath(directory); }
            // SDK约定仅在加载器已成功装载时抛出此异常；保留业务宿主既有WebView，不改其环境。
            catch (InvalidOperationException) { }
            _configured = true;
        }
    }
}

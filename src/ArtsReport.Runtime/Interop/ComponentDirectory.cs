using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ArtsReport.Runtime.Interop;

/// <summary>只为独立的 Native AOT 组件设置资源根目录。JIT 保留 hostfxr 的应用配置。</summary>
internal static class ComponentDirectory
{
    private static readonly Lazy<string> DirectoryPath = new(Configure);

    /// <summary>原生调用者可能是另一个目录下的解释器、JVM 或宿主，首次调用应先初始化组件路径。</summary>
    internal static void EnsureInitialized()
    {
        if (OperatingSystem.IsWindows() && !RuntimeFeature.IsDynamicCodeSupported) _ = DirectoryPath.Value;
    }

    /// <summary>通过自身导出函数定位已加载模块。只修改此独立 AOT 运行时的应用上下文，不修改进程工作目录与 PATH。</summary>
    /// <returns>带末尾分隔符的绝对路径。</returns>
    /// <exception cref="Win32Exception">Windows 无法定位本机映像。</exception>
    private static unsafe string Configure()
    {
        var address = (nint)(delegate* unmanaged<int>)&RuntimeExports.Capabilities;
        if (!GetModuleHandleExW(6, address, out nint module)) throw new Win32Exception(Marshal.GetLastWin32Error());
        char* buffer = stackalloc char[32768];
        uint length = GetModuleFileNameW(module, buffer, 32768);
        if (length == 0 || length >= 32768) throw new Win32Exception(Marshal.GetLastWin32Error());
        string path = Path.GetDirectoryName(new string(buffer, 0, (int)length))! + Path.DirectorySeparatorChar;
        // Native AOT 的本机库搜索不会自动使用组件目录，且运行时目录不能写入宿主的全局 PATH。
        // 和 AOT 运行库一样，这些依赖保留至进程退出。
        foreach (string file in new[] { "libHarfBuzzSharp.dll", "libSkiaSharp.dll", "av_libglesv2.dll" })
        {
            string dependency = Path.Combine(path, file);
            if (File.Exists(dependency)) NativeLibrary.Load(dependency);
        }
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", path);
        return path;
    }

    /// <summary>按导出地址获得所在模块，不增加模块引用计数。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);

    /// <summary>读取当前进程中指定模块的完整文件名。</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern unsafe uint GetModuleFileNameW(nint module, char* buffer, uint capacity);
}

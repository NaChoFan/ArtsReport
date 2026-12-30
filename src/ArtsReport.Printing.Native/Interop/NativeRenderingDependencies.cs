using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Native;

/// <summary>Windows原生组件按自身路径加载图形依赖，不要求调用程序修改全局PATH或工作目录。</summary>
internal static class NativeRenderingDependencies
{
    // Native AOT组件通常不是进程入口；AppContext.BaseDirectory可能是业务系统目录，不能用于定位本组件依赖。
    private static readonly Lazy<nint[]> Handles = new(LoadWindowsLibraries);

    /// <summary>托管测试沿用.NET依赖解析；Windows AOT从导出函数地址定位组件，并仅预加载同目录的明确依赖。</summary>
    internal static void EnsureLoaded()
    {
        if (OperatingSystem.IsWindows() && !RuntimeFeature.IsDynamicCodeSupported) _ = Handles.Value;
    }

    /// <summary>Windows AOT 组件可能由其他目录的程序加载，使用导出地址定位组件自己的依赖。</summary>
    /// <returns>原生模块目录，普通托管调用和非 Windows 平台返回应用目录。</returns>
    internal static unsafe string GetComponentDirectory()
    {
        if (!OperatingSystem.IsWindows() || RuntimeFeature.IsDynamicCodeSupported) return AppContext.BaseDirectory;
        nint address = (nint)(delegate* unmanaged<nint, nint, nint, nint, int>)&NativePrintApi.ExportPdf;
        // FROM_ADDRESS | UNCHANGED_REFCOUNT：只定位当前原生模块，不增加其引用计数。
        if (!GetModuleHandleEx(6, address, out nint module)) throw SystemFailure("定位报表原生模块");
        char* pathBuffer = stackalloc char[32768];
        uint length = GetModuleFileName(module, (nint)pathBuffer, 32768);
        if (length == 0) throw SystemFailure("读取报表原生模块路径");
        if (length >= 32768) throw new PrintException("报表原生模块路径超出长度限制。");
        return Path.GetDirectoryName(new string(pathBuffer, 0, checked((int)length)))
            ?? throw new PrintException("无法确定报表原生模块所在目录。");
    }

    /// <summary>只加载组件目录内的图形依赖，不在打印已有 PDF 时加载渲染器。</summary>
    /// <returns>保持到本模块卸载的依赖句柄。</returns>
    private static nint[] LoadWindowsLibraries()
    {
        string directory = GetComponentDirectory();
        string[] paths = [Path.Combine(directory, "libSkiaSharp.dll"), Path.Combine(directory, "libHarfBuzzSharp.dll")];
        foreach (string path in paths)
            if (!File.Exists(path)) throw new PrintException($"报表原生图形依赖缺失，请完整部署发布目录：{path}");

        List<nint> loaded = [];
        try
        {
            foreach (string path in paths) loaded.Add(NativeLibrary.Load(path));
            // 图形对象可能跨多次导出使用；依赖句柄跟随原生组件生命周期保留，不能在单次请求后卸载。
            return loaded.ToArray();
        }
        catch
        {
            foreach (nint handle in loaded) NativeLibrary.Free(handle);
            throw;
        }
    }

    private static PrintException SystemFailure(string operation)
    {
        int error = Marshal.GetLastWin32Error();
        return new PrintException($"{operation}失败（Win32 {error}）：{new Win32Exception(error).Message}");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleExW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetModuleHandleEx(uint flags, nint address, out nint module);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", ExactSpelling = true, SetLastError = true)]
    private static extern uint GetModuleFileName(nint module, nint buffer, uint size);
}

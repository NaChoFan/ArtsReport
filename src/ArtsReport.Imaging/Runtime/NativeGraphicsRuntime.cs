using System.Runtime.InteropServices;

namespace ArtsReport.Imaging;

/// <summary>为直接引用DLL的Windows应用定位已部署的图形原生依赖；不查询设备、不修改PATH。</summary>
public static class NativeGraphicsRuntime
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, nint> Loaded = new(StringComparer.Ordinal);

    /// <summary>按当前进程架构装载runtimes目录内的图形库；缺少本地副本时仍交给正常NuGet运行时解析。</summary>
    /// <remarks>原生库由图形引擎在进程范围共享，句柄保留至进程结束，不随单张报表卸载；不改变非Windows平台解析。</remarks>
    public static void EnsureWindowsLibraries()
    {
        if (!OperatingSystem.IsWindows()) return;
        string? architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64", Architecture.X86 => "x86", Architecture.Arm64 => "arm64", _ => null,
        };
        if (architecture is null) return;
        lock (Gate)
        {
            foreach (string name in new[] { "libSkiaSharp.dll", "libHarfBuzzSharp.dll" })
            {
                string path = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-" + architecture, "native", name);
                if (!Loaded.ContainsKey(path) && File.Exists(path)) Loaded.Add(path, NativeLibrary.Load(path));
            }
        }
    }
}

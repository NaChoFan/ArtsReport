using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ArtsReport.Runtime.Interop;

/// <summary>统一原生调用的 UTF-8、线程错误槽和返回码。用户脚本及原始业务数据不进入日志。</summary>
internal static class RuntimeBoundary
{
    [ThreadStatic] private static string? _error;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>按本次部署检测能力。AOT 需存在对应的可执行宿主，禁用脚本的构建忽略目录残留。</summary>
    internal static int Features
    {
        get
        {
            int flags = RuntimeFeature.IsDynamicCodeSupported ? 2 : 1;
#if AR_DESKTOP
            flags |= 8;
#endif
#if AR_SCRIPTS
            if (RuntimeFeature.IsDynamicCodeSupported || File.Exists(Path.Combine(AppContext.BaseDirectory, "ScriptHost",
                OperatingSystem.IsWindows() ? "ArtsReport.ScriptHost.exe" : "ArtsReport.ScriptHost"))) flags |= 4;
#endif
            return flags;
        }
    }

    /// <summary>未安装脚本组件时在任何用户代码执行前明确失败。</summary>
    internal static void RequireScripts()
    {
        if ((Features & 4) == 0) throw new PlatformNotSupportedException("本次部署未安装 C# 脚本组件或缺少 ScriptHost。");
    }

    /// <summary>在原始调用线程捕获异常，避免托管异常越过 ABI。</summary>
    /// <param name="operation">当前原生操作，必须在返回前完成。</param>
    /// <returns>成功为零，参数错误为一，执行失败为二，容量不足为三，缺少功能为四。</returns>
    internal static int Invoke(Action operation)
    {
        try { ComponentDirectory.EnsureInitialized(); operation(); _error = null; return 0; }
        catch (Exception error)
        {
            _error = error.Message;
            return error switch
            {
                ArgumentException => 1, InsufficientMemoryException => 3, PlatformNotSupportedException => 4, _ => 2
            };
        }
    }

    /// <summary>从有效的以零结尾的 C 字符串读取严格 UTF-8，拒绝空指针和超长输入。</summary>
    /// <param name="address">调用方持有的可读地址。</param>
    /// <returns>独立的托管字符串。</returns>
    internal static unsafe string Read(nint address)
    {
        if (address == 0) throw new ArgumentNullException(nameof(address));
        const int limit = 64 * 1024 * 1024;
        byte* bytes = (byte*)address;
        int length = 0;
        while (length < limit && bytes[length] != 0) length++;
        if (length == limit) throw new ArgumentException("输入超过 64 MiB 或缺少结束符。");
        return Utf8.GetString(bytes, length);
    }

    /// <summary>原子检查容量，避免输出半个多字节字符。不会因容量不足重放脚本。</summary>
    /// <param name="text">标量文本。</param>
    /// <param name="address">调用方的可写缓冲区。</param>
    /// <param name="capacity">包含结尾零的字节容量。</param>
    internal static unsafe void Write(string text, nint address, int capacity)
    {
        if (address == 0 || capacity <= 0) throw new ArgumentException("输出缓冲区无效。");
        var buffer = new Span<byte>((void*)address, capacity);
        buffer[0] = 0;
        if (Utf8.GetByteCount(text) >= capacity) throw new InsufficientMemoryException("缓冲区不足。若脚本已执行，请勿自动重试。");
        if (text.Contains('\0')) throw new ArgumentException("返回文本含零字符。");
        buffer[Utf8.GetBytes(text, buffer)] = 0;
    }

    /// <summary>读取同一线程的最后一次错误，不覆盖原错误。</summary>
    /// <param name="buffer">可写目标。</param>
    /// <param name="capacity">含结束符的容量。</param>
    /// <returns>成功为零。</returns>
    internal static int LastError(nint buffer, int capacity)
    {
        try { Write(_error ?? "", buffer, capacity); return 0; }
        catch (InsufficientMemoryException) { return 3; }
        catch (Exception) { return 1; }
    }
}

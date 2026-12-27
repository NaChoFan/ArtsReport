using System.Runtime.InteropServices;

namespace NativeSmokeTest.Interop;

/// <summary>为一次原生调用持有返回文本的非托管缓冲区。</summary>
internal sealed class NativeBuffer : IDisposable
{
    private NativeBuffer(IntPtr pointer, int size)
    {
        Pointer = pointer;
        Size = size;
    }

    /// <summary>传给原生函数的缓冲区起始地址。</summary>
    internal IntPtr Pointer { get; }

    /// <summary>当前缓冲区可写入的字节数。</summary>
    internal int Size { get; }

    /// <summary>按原生接口要求的字节数申请缓冲区，调用方负责释放。</summary>
    internal static NativeBuffer Allocate(int size) => new(Marshal.AllocHGlobal(size), size);

    /// <summary>读取原生函数写入的以零字节结尾的 UTF-8 文本。</summary>
    internal string ReadString() => Marshal.PtrToStringUTF8(Pointer) ?? string.Empty;

    /// <summary>归还本次调用申请的非托管内存。</summary>
    public void Dispose() => Marshal.FreeHGlobal(Pointer);
}

using System.Runtime.InteropServices;
using System.Text;

namespace ArtsReport.Printing.Native;

/// <summary>
/// 提供 Native C ABI 与托管 UTF-8 字符串之间的转换能力。
/// </summary>
internal static class NativeUtf8String
{
    /// <summary>
    /// 从以零结尾的 UTF-8 字符串指针读取文本。
    /// </summary>
    /// <param name="pointer">字符串指针。</param>
    /// <returns>托管字符串。空指针返回空。</returns>
    public static string? Read(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        return Marshal.PtrToStringUTF8(pointer);
    }

    /// <summary>
    /// 将文本写入 UTF-8 输出缓冲区，并保证零结尾。
    /// </summary>
    /// <param name="value">待写入文本。</param>
    /// <param name="buffer">输出缓冲区。</param>
    /// <param name="bufferSize">缓冲区大小。</param>
    /// <returns>成功写入返回 true；缓冲区不足返回 false。</returns>
    public static bool TryWrite(string value, IntPtr buffer, int bufferSize)
    {
        if (buffer == IntPtr.Zero || bufferSize <= 0)
        {
            return false;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(value);

        if (bytes.Length + 1 > bufferSize)
        {
            return false;
        }

        Marshal.Copy(bytes, 0, buffer, bytes.Length);
        Marshal.WriteByte(buffer, bytes.Length, 0);
        return true;
    }
}

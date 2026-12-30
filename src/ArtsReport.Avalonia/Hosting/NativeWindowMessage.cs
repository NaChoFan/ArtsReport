using System.Runtime.InteropServices;

namespace ArtsReport.Avalonia.Hosting;

/// <summary>Win32 MSG 的原生布局，保留系统分派所需的全部字段及保留位。</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeWindowMessage
{
    internal nint Window;
    internal uint Id;
    internal nuint WParam;
    internal nint LParam;
    internal uint Time;
    internal int X;
    internal int Y;
    internal uint Private;
}

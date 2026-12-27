using System.IO;

namespace ArtsReport.DesktopHost.Protocol;

// 损坏控制帧和合法取消分开记录，正常EOF仅表示控制输入结束。
internal sealed class WindowControl(CancellationTokenSource cancellation)
{
    private string? _failure;
    internal string? Failure => Volatile.Read(ref _failure);
    internal void Read(Stream input)
    {
        try
        {
            string? frame;
            while ((frame = HostProtocol.ReadFrame(input)) is not null)
            {
                using var command = HostProtocol.Parse(frame);
                HostProtocol.RequireFields(command.RootElement, "version", "command");
                if (command.RootElement.GetProperty("command").GetString() != "cancel") throw new InvalidDataException("未知窗口控制命令。");
                cancellation.Cancel(); return;
            }
        }
        catch (ObjectDisposedException) { }
        catch (Exception error)
        {
            Volatile.Write(ref _failure, "窗口控制流损坏：" + error.Message);
            try { cancellation.Cancel(); } catch (ObjectDisposedException) { }
        }
    }
}

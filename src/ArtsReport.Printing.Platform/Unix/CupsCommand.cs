using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>隔离 CUPS 客户端的执行环境、管道和运行时限。每个命令只启动一次。</summary>
internal static class CupsCommand
{
    /// <summary>固定使用系统安装的客户端及可解析的消息语言，不影响宿主的区域设置。</summary>
    /// <param name="name">后端指定的 lp 或 lpstat。</param>
    /// <returns>独立进程的启动信息。所有参数由调用方通过 ArgumentList 传入。</returns>
    internal static ProcessStartInfo Create(string name)
    {
        var command = new ProcessStartInfo(Path.Combine("/usr/bin", name))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // Apple CUPS 在 SOFTWARE 存在时才优先采用 LANG，其他实现可读取 LC_MESSAGES。
        command.Environment["SOFTWARE"] = "ArtsReport";
        command.Environment["LANG"] = "C";
        command.Environment["LC_ALL"] = "C";
        command.Environment["LC_MESSAGES"] = "C";
        command.Environment["LC_CTYPE"] = "C.UTF-8";
        foreach (string key in command.Environment.Keys.Where(key => key.StartsWith("PrintAgent__", StringComparison.OrdinalIgnoreCase)).ToArray())
            command.Environment.Remove(key);
        return command;
    }

    /// <summary>同时读取两个输出流，防止进程因管道写满而阻塞。提交启动后不因浏览器断开而中断。</summary>
    /// <param name="command">已组装的系统客户端和参数。</param>
    /// <param name="token">查询和提交前可取消，提交开始后只受运行时限约束。</param>
    /// <returns>一次客户端退出的状态与输出。</returns>
    /// <exception cref="PrintException">执行超时或通信异常，提交结果可能未知。</exception>
    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(ProcessStartInfo command, CancellationToken token)
    {
        bool submitting = Path.GetFileName(command.FileName) == "lp";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(submitting ? CancellationToken.None : token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        token.ThrowIfCancellationRequested();
        using Process process = Process.Start(command) ?? throw new PrintException("无法启动 CUPS 客户端。");
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception stopError) when (stopError is Win32Exception or InvalidOperationException)
            {
                Trace.TraceWarning("无法停止 CUPS 客户端，{0}", stopError.Message);
            }

            if (!submitting) token.ThrowIfCancellationRequested();
            throw new PrintException(submitting
                ? "CUPS 客户端超时或通信中断，提交状态不明，请核对打印队列，勿自动重试。"
                : "CUPS 打印机查询超时或通信中断，请检查打印服务。");
        }
    }
}

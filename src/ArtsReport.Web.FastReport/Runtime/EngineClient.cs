using System.Diagnostics;
using System.Text.Json;
using ArtsReport.Web.Protocol;
using FastReport.Utils;

namespace ArtsReport.Web.Runtime;

/// <summary>为旧 CLR 启动随包交付的本机 .NET 8 引擎。请求仅经匿名管道传递。</summary>
internal static class EngineClient
{
    private static readonly SemaphoreSlim Slots = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 8));

    /// <summary>并发与等待时间有界，取消或通信失败时终止本次子进程，避免后台继续持有报表。</summary>
    internal static async Task<EngineOutput> ExecuteAsync(EngineInput input, CancellationToken token = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        token = deadline.Token;
        await Slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "ArtsReport", "engine", "ArtsReport.Web.Engine.dll");
            if (!File.Exists(path)) throw new FileNotFoundException("缺少随包交付的 ArtsReport 排版程序。", path);
            // linux-x64 包随附自包含入口，部署机不必另装第二个运行时。
            string executable = Path.ChangeExtension(path, null);
            bool bundled = OperatingSystem.IsLinux() && File.Exists(executable);
            var start = new ProcessStartInfo(bundled ? executable : "dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(path)!,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            if (!bundled) start.ArgumentList.Add(path);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 ArtsReport 排版程序。");
            try
            {
                var errors = process.StandardError.ReadToEndAsync();
                await JsonSerializer.SerializeAsync(process.StandardInput.BaseStream, input, cancellationToken: token).ConfigureAwait(false);
                process.StandardInput.Close();
                var output = await JsonSerializer.DeserializeAsync<EngineOutput>(process.StandardOutput.BaseStream, cancellationToken: token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                if (process.ExitCode != 0 || output is null) throw new CompilerException("报表引擎异常退出，请检查 .NET 8 运行时及本机依赖。");
                if (output.Error is not null) throw new CompilerException(output.Error);
                return output;
            }
            finally
            {
                if (!process.HasExited) process.Kill(true);
            }
        }
        finally { Slots.Release(); }
    }
}

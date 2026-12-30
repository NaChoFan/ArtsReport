using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArtsReport.Scripting;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>管理单个已授权脚本会话的本地宿主进程。首个请求启动，后续请求复用同一脚本实例。</summary>
internal sealed class ScriptHostProcess : IDisposable
{
    private readonly object _gate = new();
    private Process? _process;
    private bool _busy;
    private bool _disposed;

    private int _completedLeases;

    /// <summary>当前进程在资源限制内且未占用时才可复用，进程退出或系统无法查询使用量时保守淘汰。</summary>
    internal bool IsHealthy
    {
        get
        {
            lock (_gate)
            {
                if (_busy || _disposed || _process is null || _completedLeases >= 16) return false;
                try
                {
                    _process.Refresh();
                    return !_process.HasExited && _process.WorkingSet64 <= 512L * 1024 * 1024;
                }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    return false;
                }
            }
        }
    }

    /// <summary>请求销毁当前会话。仅严格匹配本次重置令牌及干净应答时允许再次出租。</summary>
    /// <returns>超时、旧版宿主、不完整应答和超过使用次数时返回失败，由调用方销毁进程。</returns>
    internal bool TryReset()
    {
        if (++_completedLeases >= 16 || !IsHealthy) return false;
        string token = Guid.NewGuid().ToString("N");
        var request = new ScriptRequest
        {
            Version = ScriptProtocolJsonContext.Version, Operation = ScriptOperation.Reset, Code = token,
            Context = new(), Culture = "", UICulture = ""
        };
        try
        {
            ScriptReply reply = SendAsync(request, TimeSpan.FromSeconds(2), CancellationToken.None).GetAwaiter().GetResult();
            return reply is { Version: ScriptProtocolJsonContext.Version, Error: null, Aborted: false,
                Result: null, Parameters: null, Template: null, NeedRefresh: false, ExpressionError: false }
                && reply.ResetToken == token;
        }
        catch (Exception error) when (error is ReportScriptException or InvalidOperationException or OperationCanceledException or IOException)
        {
            // 已完成的报表不能因回收失败改变结果。调用者关闭进程，不重试可能已有副作用的脚本。
            return false;
        }
    }

    /// <summary>会话是否已主动释放或因取消、超时、通信错误退役。退役后禁止重放请求。</summary>
    internal bool IsDisposed => Volatile.Read(ref _disposed);

    /// <summary>独占会话完成一次请求和应答。接收失败时无法断定脚本是否已经执行，必须关闭会话。</summary>
    /// <param name="request">已获宿主授权的脚本操作及上下文。</param>
    /// <param name="timeout">单次请求的最长等待时间，包含首次启动、编译和通信。</param>
    /// <param name="cancellationToken">取消后终止宿主进程，避免无限循环或同步阻塞占用资源。</param>
    /// <returns>业务层应答，脚本执行错误由调用方按应答内容解释。</returns>
    /// <exception cref="PlatformNotSupportedException">发布目录缺失宿主或当前平台无法启动它。</exception>
    /// <exception cref="OperationCanceledException">调用方取消了本次请求。</exception>
    /// <exception cref="ReportScriptException">等待超时、进程退出或通信失败。</exception>
    internal async Task<ScriptReply> SendAsync(ScriptRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        Process process = BeginRequest();
        try
        {
            // 匿名管道可能已经进入不可取消的同步系统调用。终止对端使阻塞中的读写也能退出。
            using var registration = deadline.Token.UnsafeRegister(static state => ((ScriptHostProcess)state!).Dispose(), this);
            CancellationToken token = deadline.Token;
            token.ThrowIfCancellationRequested();
            await ScriptProtocolFrame.WriteAsync(process.StandardInput.BaseStream, request,
                ScriptProtocolJsonContext.Default.ScriptRequest, token).ConfigureAwait(false);
            ScriptReply? reply = await ScriptProtocolFrame.ReadAsync(process.StandardOutput.BaseStream,
                ScriptProtocolJsonContext.Default.ScriptReply, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return reply ?? throw new EndOfStreamException("ScriptHost 未返回应答就已退出。");
        }
        catch (Exception error)
        {
            Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
                throw new ReportScriptException("ScriptHost 等待超时，已终止当前脚本会话。", new TimeoutException());
            if (error is InvalidDataException) throw new ReportScriptException(error.Message, error);
            if (error is IOException or JsonException or InvalidOperationException or Win32Exception)
                throw new ReportScriptException("ScriptHost 通信失败，请检查随应用部署的宿主版本及本机运行依赖。", error);
            throw;
        }
        finally
        {
            lock (_gate) _busy = false;
        }
    }

    /// <summary>取得当前会话的独占使用权。只有首个通过取消检查的请求会启动宿主。</summary>
    /// <returns>专属于当前脚本实例的进程。</returns>
    /// <exception cref="InvalidOperationException">并发请求会混淆脚本状态和应答次序，须由调用端串行等待。</exception>
    private Process BeginRequest()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_busy) throw new InvalidOperationException("同一 ScriptHost 会话的上一次调用尚未结束。");
            _process ??= StartHost();
            _busy = true;
            return _process;
        }
    }

    /// <summary>仅从应用基目录下的固定位置启动自包含程序。命令行只传父进程号，脚本与业务数据仅走管道。</summary>
    /// <returns>已重定向三个标准流的子进程。</returns>
    /// <exception cref="PlatformNotSupportedException">找不到对应运行时的宿主程序，或系统禁止执行。</exception>
    private static Process StartHost()
    {
        const string name = "ArtsReport.ScriptHost";
        string folder = Path.Combine(AppContext.BaseDirectory, "ScriptHost");
        string path = Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name);
        if (!File.Exists(path))
            throw new PlatformNotSupportedException($"缺少 ScriptHost 程序 {path}。请使用包含目标运行时的 Integration 包发布，并完整部署 ScriptHost 目录。");
        var start = new ProcessStartInfo(path)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        try
        {
            Process process = Process.Start(start) ?? throw new InvalidOperationException("未取得 ScriptHost 进程。");
            _ = DiscardErrorsAsync(process.StandardError.BaseStream);
            return process;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            throw new PlatformNotSupportedException("无法启动 ScriptHost，请检查宿主平台、执行权限和进程启动策略。", error);
        }
    }

    /// <summary>持续排空宿主诊断，防止写满错误管道造成死锁。脚本可能输出敏感数据，诊断不缓存也不转发。</summary>
    /// <param name="errors">由当前子进程独占的标准错误流，随会话释放。</param>
    private static async Task DiscardErrorsAsync(Stream errors)
    {
        try { await errors.CopyToAsync(Stream.Null).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // 会话结束时父端会主动关闭管道，异常退出则由应答读取端报告。
        }
    }

    /// <summary>退役会话并回收子进程。可从取消回调、请求异常及报表释放路径重复调用。</summary>
    public void Dispose()
    {
        Process? process;
        lock (_gate)
        {
            if (_disposed) return;
            Volatile.Write(ref _disposed, true);
            process = _process;
            _process = null;
        }
        if (process is null) return;
        using (process)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.WaitForExit(1000);
            }
            catch (InvalidOperationException)
            {
                // 进程可能在检查与终止之间自行退出。
            }
            catch (Exception error) when (error is Win32Exception or AggregateException or NotSupportedException)
            {
                // 某些平台不允许枚举后代进程，仍须终止直接启动的宿主。
                if (!process.HasExited) process.Kill();
            }
        }
    }

    /// <summary>供独立宿主入口使用。重定向脚本的常规控制台输入输出，保留原始管道专供协议使用。</summary>
    /// <param name="dispatch">在同一报表实例上顺序执行请求，并将脚本错误转换为业务应答的处理函数。</param>
    /// <returns>父端正常关闭输入后完成。帧损坏或通信异常时退出程序，不尝试恢复不确定的脚本状态。</returns>
    internal static async Task RunAsync(Func<ScriptRequest, Task<ScriptReply>> dispatch)
    {
        using Stream input = Console.OpenStandardInput();
        using Stream output = Console.OpenStandardOutput();
        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        using Process parent = WatchParent();
        ScriptProtocolJsonContext contract = ScriptProtocolJsonContext.Default;
        while (await ScriptProtocolFrame.ReadAsync(input, contract.ScriptRequest, CancellationToken.None).ConfigureAwait(false) is { } request)
        {
            ScriptReply reply = await dispatch(request).ConfigureAwait(false);
            await ScriptProtocolFrame.WriteAsync(output, reply, contract.ScriptReply, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>在子进程内监视启动方，即使同步脚本卡住无法读取管道结束信号，父进程退出也会终止当前宿主。</summary>
    /// <returns>由宿主主循环持有并负责释放的父进程观察句柄。</returns>
    /// <exception cref="InvalidOperationException">入口参数无效或未使用重定向管道启动。</exception>
    private static Process WatchParent()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length != 2 || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
            id <= 0 || id == Environment.ProcessId || !Console.IsInputRedirected || !Console.IsOutputRedirected)
            throw new InvalidOperationException("ScriptHost 仅支持由 Integration 通过匿名管道启动。");
        Process parent = Process.GetProcessById(id);
        parent.Exited += static (_, _) => Environment.Exit(0);
        parent.EnableRaisingEvents = true;
        return parent;
    }
}

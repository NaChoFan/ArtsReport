using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration.ScriptHosting;
using ArtsReport.Scripting;

namespace ArtsReport.Integration;

public partial class Report
{
    private RemoteScriptSession? _remoteScript;
    private RemoteScriptSession? _standaloneScript;

    /// <summary>只在显式调用时启动独立进程，不覆盖已准备的模板脚本实例。</summary>
    private async Task<object?> ExecuteRemoteScriptAsync(string script, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(script);
        cancellationToken.ThrowIfCancellationRequested();
        using var remote = new RemoteScriptSession(this, null);
        lock (_preparationGate)
        {
            ThrowIfDisposed();
            EnsureRetainedScriptIdle();
            _standaloneScript = remote;
        }
        try
        {
            ReportExecutionContext context = new() { Parameters = CreateParameters() };
            return await remote.SendAsync(ScriptOperation.Execute, script, context, cancellationToken).ConfigureAwait(false);
        }
        finally { lock (_preparationGate) _standaloneScript = null; }
    }

    /// <summary>为当前可信模板建立专属进程，后续事件、行表达式和准备后的方法共用同一个脚本实例。</summary>
    private async Task InitializeRemoteScriptAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _scriptCancellation = cancellationToken;
        _scriptContext = new() { Parameters = CreateParameters() };
        _scriptParameters = SnapshotParameters(_scriptContext.Parameters);
        // 只有业务方明确授权且无额外程序集时才可复用。同一信任域的脚本更新也要创建新进程。
        (string Scope, string Script)? key = null;
        if (_scriptHostReuseKey is not null && _assemblies.Count == 0 && Document.ReferencedAssemblies.Count == 0)
        {
            byte[] script = Encoding.UTF8.GetBytes(Document.ScriptCode ?? string.Empty);
            key = (_scriptHostReuseKey, Convert.ToHexString(SHA256.HashData(script)));
        }
        _remoteScript = new(this, key);
        await _remoteScript.SendAsync(ScriptOperation.Initialize, "", _scriptContext, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>把 AOT 端注册的程序集标识转成子进程可加载的托管引用；原生映像本身无法提供 IL。</summary>
    private string[] GetRemoteReferences()
    {
        return _assemblies.Select(assembly =>
        {
            var name = assembly.GetName();
            string path = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
            return File.Exists(path) ? path : name.FullName;
        }).ToArray();
    }

    /// <summary>调用端只发送本会话所需的模板和类型化上下文，不运行任何 Roslyn 代码。</summary>
    private sealed class RemoteScriptSession : IDisposable
    {
        private readonly Report owner;
        private readonly (string Scope, string Script)? _key;
        private readonly ScriptHostProcess _process;
        private int _returned;
        private bool _retained;
        private bool _faulted;

        /// <summary>把信任范围固定到本次会话，后续模板编辑或释放不会把进程归到其他信任域。</summary>
        /// <param name="report">本次准备使用的报表，单次显式调用不复用进程。</param>
        /// <param name="key">已审核的复用标识，未提供时始终创建独立进程。</param>
        internal RemoteScriptSession(Report report, (string Scope, string Script)? key)
        {
            owner = report;
            _key = key;
            _process = ScriptHostPool.Rent(key);
        }

        private readonly ScriptTemplate _template = new();
        private ReportExecutionContext? _lastContext;
        private int _busy;
        private bool _inLayout;

        /// <summary>通信取消或超时后不能继续调用旧进程。</summary>
        internal bool IsDisposed => Volatile.Read(ref _returned) != 0 || _process.IsDisposed;

        /// <summary>同步宿主回调不能遗留尚未完成的远端操作。</summary>
        internal bool HasPendingWork => Volatile.Read(ref _busy) != 0;

        /// <summary>同步脚本事件及布局使用相同的有界通信。通信异步续体不依赖调用线程。</summary>
        internal object? Send(ScriptOperation operation, string code, ReportExecutionContext context, object?[]? arguments = null, bool inLayout = false) =>
            SendAsync(operation, code, context, owner._scriptCancellation, arguments, inLayout).GetAwaiter().GetResult();

        /// <summary>布局调用结束后只同步一次模板，避免为每个字段重复编码整份模板。</summary>
        internal async Task EndLayoutAsync(ReportExecutionContext context, CancellationToken cancellationToken)
        {
            if (_inLayout) await SendAsync(ScriptOperation.EndLayout, "", context, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>启动与读写均在固定宿主目录和匿名管道之间进行，不尝试查找系统 dotnet 或网络服务。</summary>
        internal async Task<object?> SendAsync(ScriptOperation operation, string code, ReportExecutionContext context,
            CancellationToken cancellationToken, object?[]? arguments = null, bool inLayout = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                throw new ReportScriptException("同一 ScriptHost 会话不能并发执行脚本。");
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _returned) != 0, this);
                var request = new ScriptRequest
                {
                    Version = ScriptProtocolJsonContext.Version, Operation = operation, Code = code,
                    Template = _inLayout ? null : _template.Capture(owner.Document),
                    References = operation is ScriptOperation.Initialize or ScriptOperation.Execute ? owner.GetRemoteReferences() : [],
                    Context = ScriptContextSnapshot.Capture(context, !ReferenceEquals(context, _lastContext)),
                    Arguments = arguments?.Select(ScriptValue.From).ToArray(),
                    InLayout = inLayout, Running = owner.IsRunning, Aborted = owner.Aborted, NeedRefresh = owner.NeedRefresh,
                    Timeout = owner.ScriptWaitTimeout, Culture = CultureInfo.CurrentCulture.Name, UICulture = CultureInfo.CurrentUICulture.Name
                };
                ScriptReply reply = await _process.SendAsync(request, request.Timeout, cancellationToken).ConfigureAwait(false);
                if (reply.Version != ScriptProtocolJsonContext.Version || reply.ResetToken is not null)
                    throw new ReportScriptException("ScriptHost 协议版本不匹配，请完整更新发布目录。");
                if (reply.Error is { } error)
                {
                    if (reply.ExpressionError) throw new ReportExpressionException(error);
                    throw new ReportScriptException(error);
                }
                _lastContext = context;
                _inLayout = inLayout;
                cancellationToken.ThrowIfCancellationRequested();
                owner.ThrowIfDisposed();
                if (reply.Template is { } bytes) owner._document = _template.Read(bytes);
                if (reply.Parameters is not null)
                {
                    foreach (var (name, value) in reply.Parameters)
                    {
                        object? restored = value.ToObject();
                        context.Parameters.Set(name, restored);
                        owner.SetParameter(name, restored);
                    }
                }
                if (request.NeedRefresh != reply.NeedRefresh) owner.NeedRefresh = reply.NeedRefresh;
                if (reply.Aborted && !request.Aborted)
                {
                    owner.Abort();
                    cancellationToken.ThrowIfCancellationRequested();
                }
                object? result = reply.Result?.ToObject();
                _faulted |= reply.Aborted || request.Aborted;
                _retained |= operation == ScriptOperation.Retain;
                return result;
            }
            catch
            {
                // 留给原有结束事件完成清理的机会，但本次会话永远不能再进入空闲池。
                _faulted = true;
                throw;
            }
            finally { Volatile.Write(ref _busy, 0); }
        }

        /// <summary>先阻止后续操作，再归还成功会话。活动请求、失败及未完成准备都会终止进程。</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _returned, 1) != 0) return;
            if (HasPendingWork || !_retained || _faulted || _key is null) _process.Dispose();
            else ScriptHostPool.Return(_key, _process);
        }
    }
}

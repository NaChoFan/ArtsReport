namespace ArtsReport.Integration;

public partial class Report
{
    private string? _scriptHostReuseKey;

    /// <summary>允许已审核的模板在同一信任域内复用独立脚本进程。默认为 null，每次准备使用独立进程。</summary>
    /// <remarks>
    /// 由业务宿主按租户、模板及引用版本指定，不能采用模板自身提供的值。仅用于允许共享进程状态的可信脚本，
    /// 不隔离静态变量或后台任务。不会授予执行权限，不影响进程内执行及单次显式脚本。
    /// </remarks>
    public string? ScriptHostReuseKey
    {
        get { ThrowIfDisposed(); return _scriptHostReuseKey; }
        set
        {
            ThrowIfDisposed();
            EnsurePreparationIdle();
            if (value is not null && (string.IsNullOrWhiteSpace(value) || value.Length > 256))
                throw new ArgumentException("脚本宿主复用键须为 1 至 256 个字符的非空白标识，或用 null 关闭复用。", nameof(value));
            if (value == _scriptHostReuseKey) return;
            RetireRetainedScript();
            _scriptHostReuseKey = value;
        }
    }
}

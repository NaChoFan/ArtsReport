using System.Text;
using System.Text.Json;
using ArtsReport.Rendering;
#if AR_DESKTOP
using ProductReport = ArtsReport.Avalonia.Report;
#else
using ProductReport = ArtsReport.Integration.Report;
#endif

namespace ArtsReport.Runtime.Interop;

/// <summary>单个报表句柄独占数据和模板，重新加载后不复用旧样本、授权或准备页。</summary>
internal sealed class ReportSession : IDisposable
{
    private readonly Dictionary<string, string> _tables = new(StringComparer.OrdinalIgnoreCase);
    private ProductReport _report = new();
    private bool _loaded;
    private bool _prepared;
    private string? _scope;

    /// <summary>换模板先清除可导出状态；失败后禁止误用上一份单据。</summary>
    /// <param name="path">本机模板路径。</param>
    /// <param name="allowBlank">仅在交互设计时允许指定尚未创建的模板。</param>
    internal void Load(string path, bool allowBlank = false)
    {
        _loaded = _prepared = false;
        _tables.Clear();
        _scope = null;
        _report.Dispose();
        _report = new();
        (allowBlank ? _report.LoadOrCreateAsync(path) : _report.LoadAsync(path)).GetAwaiter().GetResult();
        _loaded = true;
    }

    /// <summary>绑定单表或具名数据源，设计器需另外授权才可访问。</summary>
    /// <param name="name">模板内的表名。</param>
    /// <param name="json">单行或多行 JSON 数组。</param>
    internal void Register(string name, string json)
    {
        RequireLoaded();
        using JsonDocument data = JsonDocument.Parse(json);
        if (data.RootElement.ValueKind != JsonValueKind.Array ||
            data.RootElement.EnumerateArray().Any(row => row.ValueKind != JsonValueKind.Object))
            throw new ArgumentException("数据表必须是 JSON 对象数组。");
        _report.RegisterJsonData(name, json);
        _tables[name] = json;
        _prepared = false;
    }

    /// <summary>设置文本参数并使原准备页失效。</summary>
    /// <param name="name">参数名。</param>
    /// <param name="value">本次业务值。</param>
    internal void SetParameter(string name, string value)
    {
        RequireLoaded();
        _report.SetParameter(name, value);
        _prepared = false;
    }

    /// <summary>显式指定允许共享进程静态状态的信任范围。它本身不授予脚本权限。</summary>
    /// <param name="key">由业务系统指定的租户、可信模板和引用版本标识；空值禁用。</param>
    internal void SetScope(string? key)
    {
        RequireLoaded();
        _report.ScriptHostReuseKey = key;
        _scope = key;
    }

    /// <summary>按本次授权准备全部页面。失败不能继续导出旧数据。</summary>
    /// <param name="flags">脚本与进程复用标志。</param>
    internal void Prepare(int flags)
    {
        _prepared = false;
        Configure(flags, false);
        _report.PrepareAsync().GetAwaiter().GetResult();
        _prepared = true;
    }

    /// <summary>显示正式产品窗口，整个会话持有报表，窗口关闭后才释放所有权。</summary>
    /// <param name="owner">原生窗口句柄。</param>
    /// <param name="mode">一为预览，二为设计。</param>
    /// <param name="flags">本次明确允许的授权标志。</param>
    internal void Show(nint owner, int mode, int flags)
    {
#if AR_DESKTOP
        if (mode is not (1 or 2)) throw new ArgumentException("未知的窗口类型。");
        _prepared = false;
        Configure(flags, mode == 2);
        if (mode == 2)
        {
            _report.ClearDesignerPreviewData();
            if ((flags & 1) != 0) _report.SetDesignerPreviewDataAsync(Samples()).GetAwaiter().GetResult();
        }
        Avalonia.NativeDialogs.Show(_report, owner, mode == 2);
#else
        throw new PlatformNotSupportedException("当前版本没有安装桌面组件。");
#endif
    }

    /// <summary>构造版本化的设计器数据，不传入业务参数或文件路径。</summary>
    /// <returns>通过 JSON 验证的具名数据表。</returns>
    private string Samples()
    {
        if (_tables.Count == 0) throw new ArgumentException("没有注册设计样本。");
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteStartObject("dataSources");
            foreach (var table in _tables)
            {
                writer.WritePropertyName(table.Key);
                writer.WriteRawValue(table.Value);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>只在显式打印时提交任务，提交后不自动重试。</summary>
    /// <param name="printer">目标队列名，为空时按模板与系统设置选择。</param>
    /// <param name="copies">一次提交的份数，范围为 1 至 999。</param>
    internal void Print(string? printer, int copies)
    {
        if (copies is < 1 or > 999) throw new ArgumentOutOfRangeException(nameof(copies));
        Prepare(0);
        var result = _report.PrintPreparedAsync(new Printing.Core.PrintOptions { PrinterName = printer, Copies = copies }).GetAwaiter().GetResult();
        if (!result.Success) throw new InvalidOperationException(result.Message);
    }

    /// <summary>仅导出当前准备成功的页面，不重新执行脚本。文件已存在时保留原件。</summary>
    /// <param name="path">新文件路径。</param>
    /// <param name="format">一为 PDF，二为 HTML。</param>
    internal void Export(string path, int format)
    {
        if (!_prepared) throw new InvalidOperationException("请重新准备报表。");
        RenderFormat target = format switch { 1 => RenderFormat.Pdf, 2 => RenderFormat.Html,
            _ => throw new ArgumentException("未知导出格式。") };
        var content = _report.RenderPreparedAsync(target).GetAwaiter().GetResult().Content;
        using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write);
        output.Write(content);
    }

    /// <summary>检查本次权限。必须显式选择同一信任域，跨模板不继承授权。</summary>
    /// <param name="flags">样本、脚本和复用标志。</param>
    /// <param name="design">只有设计允许传入样本。</param>
    private void Configure(int flags, bool design)
    {
        RequireLoaded();
        if ((flags & ~(design ? 7 : 6)) != 0) throw new ArgumentException("当前操作不支持指定标志。");
        bool allow = (flags & 2) != 0;
        bool reuse = (flags & 4) != 0;
        if (reuse && (!allow || _scope is null)) throw new ArgumentException("启用复用前请明确授权并设置脚本信任范围。");
        if (allow) RuntimeBoundary.RequireScripts();
        _report.AllowScriptExecution = allow;
        _report.ScriptHostReuseKey = reuse ? _scope : null;
    }

    /// <summary>确保存在成功装载的模板。</summary>
    private void RequireLoaded()
    {
        if (!_loaded) throw new InvalidOperationException("请先加载有效模板。");
    }

    /// <inheritdoc />
    public void Dispose() => _report.Dispose();
}

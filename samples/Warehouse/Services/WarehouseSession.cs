using System.IO;
using ArtsReport.Rendering;
using Demo.Warehouse.Data;
using Demo.Warehouse.Reporting;

namespace Demo.Warehouse.Services;

/// <summary>将同一套模板、业务单据和报表连接绑定到一个工作目录，切换数据库时同步更新两条取数路径。</summary>
internal sealed class WarehouseSession
{
    /// <summary>从用户工作目录加载上次选择的演示库。新环境只创建本地示例数据。</summary>
    /// <param name="directory">可写的应用数据目录，验证模式使用一次性空目录。</param>
    public WarehouseSession(string directory)
    {
        DirectoryPath = Directory.CreateDirectory(directory).FullName;
        string? saved = File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath).Trim() : null;
        string file = string.IsNullOrEmpty(saved) ? DefaultDatabase : saved;
        try
        {
            if (!string.IsNullOrEmpty(saved) && !File.Exists(saved))
                throw new FileNotFoundException("上次保存的仓储演示库已移动。", saved);
            Connect(file, false);
            HasSavedConnection = !string.IsNullOrEmpty(saved);
        }
        catch (Exception) when (!string.IsNullOrEmpty(saved))
        {
            // 外部演示库移动、损坏或不可访问时保留原设置，不覆盖用户文件。
            Connect(DefaultDatabase, false);
            ConnectionWarning = "无法打开上次的演示库，已使用默认库。请在连接设置中检查路径。";
        }
    }

    /// <summary>可编辑模板、默认数据库和路径设置的根目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>默认演示库的绝对路径，可从连接设置随时切回。</summary>
    public string DefaultDatabase => Path.Combine(DirectoryPath, "warehouse.db");

    /// <summary>仅保存演示库的文件名，不存放任何账号口令。</summary>
    private string SettingsPath => Path.Combine(DirectoryPath, "database.path");

    /// <summary>当前 SQLite 文件的完整路径。</summary>
    public string DatabasePath { get; private set; } = "";

    /// <summary>业务窗口和过账逻辑共用的仓储服务。</summary>
    public WarehouseStore Store { get; private set; } = null!;

    /// <summary>使用当前连接设置的报表工厂。</summary>
    public WarehouseReports Reports { get; private set; } = null!;

    /// <summary>启动时连接失效的提示，正常打开时为空。</summary>
    public string? ConnectionWarning { get; private set; }

    /// <summary>已保存的连接有效时，工作台重启后继续使用按单号取数。</summary>
    public bool HasSavedConnection { get; private set; }

    /// <summary>无界面调用示例，仅将单号交给报表，连接异常时禁止从备用示例库导出同名单据。</summary>
    /// <param name="number">当前仓库中已过账的单据号。</param>
    /// <param name="path">尚不存在的 PDF 文件路径，父目录必须存在。</param>
    /// <returns>报表导出与文件写入完成后结束的任务。</returns>
    internal async Task ExportPdfAsync(string number, string path)
    {
        if (ConnectionWarning != null)
            throw new InvalidOperationException("上次保存的连接失效，请在工作台重新选择仓库。");
        if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("输出文件名应以 .pdf 结尾。", nameof(path));
        using var report = await Reports.CreateByNumberAsync(number.Trim());
        var result = await report.RenderAsync(RenderFormat.Pdf);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.WriteAsync(result.Content);
    }

    /// <summary>验证数据库与模板均可用后才替换当前会话，连接失败保留原库。</summary>
    /// <param name="file">用户指定的演示库文件，目录必须存在。</param>
    /// <param name="persist">仅在用户明确选择库后保存路径。</param>
    /// <param name="seedDocuments">新建时是否同时创建示例单据和库存。</param>
    public void Connect(string file, bool persist = true, bool seedDocuments = true)
    {
        string fullPath = Path.GetFullPath(file);
        var store = new WarehouseStore(fullPath);
        store.Initialize(seedDocuments);
        var reports = new WarehouseReports(Path.Combine(DirectoryPath, "Templates"), fullPath);
        reports.Initialize();
        if (persist)
        {
            File.WriteAllText(SettingsPath, fullPath);
            HasSavedConnection = true;
        }
        Store = store;
        Reports = reports;
        DatabasePath = fullPath;
        ConnectionWarning = null;
    }
}

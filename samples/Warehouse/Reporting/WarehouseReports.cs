using System.IO;
using Demo.Warehouse.Models;
using Report = ArtsReport.Wpf.Report;

namespace Demo.Warehouse.Reporting;

/// <summary>为采购入库和销售出库提供相同的设计、预览、打印入口。一次操作持有一个独立报表实例。</summary>
public sealed class WarehouseReports
{
    private readonly string _templateDirectory;
    private readonly WarehouseQueries _queries;

    /// <summary>指定每位使用者的模板目录和演示仓库数据库，数据库路径仅由宿主保管。</summary>
    /// <param name="templateDirectory">用户有写入权限的模板目录，应与程序内置模板分开。</param>
    /// <param name="databasePath">仓储业务使用的 SQLite 文件路径。仅传单号模式以只读方式打开。</param>
    public WarehouseReports(string templateDirectory, string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _templateDirectory = Path.GetFullPath(templateDirectory);
        _queries = new WarehouseQueries(Path.GetFullPath(databasePath));
    }

    /// <summary>首次使用时复制两份可编辑模板，后续启动保留用户在设计器中保存的版式。</summary>
    public void Initialize()
    {
        Directory.CreateDirectory(_templateDirectory);
        foreach (bool inbound in new[] { true, false })
        {
            string path = TemplatePath(inbound);
            if (!File.Exists(path))
            {
                File.Copy(BuiltInPath(inbound), path);
            }
        }
    }

    /// <summary>定位设计器实际读写的单据模板，预览和两种打印均从该文件重新加载。</summary>
    /// <param name="inbound">入库为真，出库为假。</param>
    /// <returns>当前单据种类对应的可编辑 JSON 模板的绝对路径。</returns>
    public string TemplatePath(bool inbound) => Path.Combine(_templateDirectory, FileName(inbound));

    /// <summary>仅重置所选单据的模板。先写同目录临时文件，再替换，避免写入中断损坏现有版式。</summary>
    /// <param name="inbound">为真时重置采购入库模板，否则重置销售出库模板。</param>
    public void ResetTemplate(bool inbound)
    {
        Directory.CreateDirectory(_templateDirectory);
        string path = TemplatePath(inbound);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(BuiltInPath(inbound), temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>将业务系统已查出的表头与明细一次性注入，本次输出无需连接数据库。</summary>
    /// <param name="document">当前完整单据及其明细快照。</param>
    /// <returns>已设置单号并绑定两张表的报表。调用方应在预览、导出或打印完成后释放。</returns>
    public Task<Report> CreateInjectedAsync(StockDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return OpenAsync(document.IsInbound, document.Number, document);
    }

    /// <summary>仅根据单号选择模板。报表准备时由引擎绑定 SQL 参数，分别读取表头和明细。</summary>
    /// <param name="number">已过账的采购入库或销售出库单号，空值或不存在的单号将被拒绝。</param>
    /// <returns>已绑定只读连接工厂的报表，调用方负责在使用后释放。</returns>
    public async Task<Report> CreateByNumberAsync(string number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        bool inbound = await _queries.IsInboundAsync(number);
        return await OpenAsync(inbound, number, null);
    }

    /// <summary>按工作台选择的取数方式打开设计器。注入模式允许传入没有过账的模拟单据。</summary>
    /// <param name="document">用于设计的单据。查询模式只使用其单号，不读取列表中的单头和明细。</param>
    /// <param name="useSql">为真时执行模板查询，为假时使用业务端提供的模拟数据。</param>
    /// <returns>设计窗口关闭后完成，随后重新预览即可读取已保存的版式。</returns>
    public Task DesignAsync(StockDocument document, bool useSql)
    {
        ArgumentNullException.ThrowIfNull(document);
        return useSql ? DesignByNumberAsync(document.Number) : DesignCoreAsync(document.Number, document);
    }

    /// <summary>仅传入模拟单号，使用当前仓库只读连接执行模板中的单头和明细查询，再打开设计器。</summary>
    /// <param name="number">当前仓库中已有的演示单号，同时作为本次预览参数 Number。</param>
    /// <returns>设计窗口关闭后完成。单号不存在或查询未获授权时，打开窗口前即失败。</returns>
    public Task DesignByNumberAsync(string number) => DesignCoreAsync(number, null);

    /// <summary>为本次设计生成临时数据，设计结束或查询失败时释放报表和预览授权。</summary>
    /// <param name="number">宿主提供的单号，使用参数绑定传入模板。</param>
    /// <param name="snapshot">业务端的模拟单据。为空时必须查询数据库，不能回退到旧的界面数据。</param>
    /// <returns>设计会话结束时完成，保存时只写入模板定义。</returns>
    private async Task DesignCoreAsync(string number, StockDocument? snapshot)
    {
        using Report report = snapshot is null
            ? await CreateByNumberAsync(number)
            : await CreateInjectedAsync(snapshot);

        // 设计器仅接收临时 JSON，不给浏览器连接字符串、数据库工厂或执行模板脚本的权限。
        string preview = await WarehouseSnapshot.PreviewAsync(report, snapshot);
        await report.SetDesignerPreviewDataAsync(preview);
        await report.DesignAsync();
    }

    /// <summary>按文件路径加载模板，并在本次运行中二选一设置数据来源。加载或绑定失败即释放报表。</summary>
    /// <param name="inbound">决定使用入库或出库模板。</param>
    /// <param name="number">仅设置运行时参数，不覆盖模板的默认值。</param>
    /// <param name="snapshot">有值时注入数据，空值时使用预配置查询。</param>
    /// <returns>可交给产品设计、预览、导出或打印 API 的新实例。</returns>
    private async Task<Report> OpenAsync(bool inbound, string number, StockDocument? snapshot)
    {
        var report = new Report();
        try
        {
            await report.LoadAsync(TemplatePath(inbound));
            report.AllowScriptExecution = false;
            report.EnableDatabaseConnections = false;
            WarehouseQueries.Validate(report.Document);
            report.SetParameter("Number", number);
            if (snapshot is null)
            {
                report.CreateDbConnection = _queries.OpenConnection;
            }
            else
            {
                WarehouseSnapshot.Bind(report, snapshot);
            }

            return report;
        }
        catch
        {
            report.Dispose();
            throw;
        }
    }

    /// <summary>确定程序随附的原始版式文件，只读使用，不受用户自定义模板修改影响。</summary>
    /// <param name="inbound">是否使用入库模板。</param>
    /// <returns>对应安装目录中的模板路径。</returns>
    private static string BuiltInPath(bool inbound) =>
        Path.Combine(AppContext.BaseDirectory, "Templates", FileName(inbound));

    /// <summary>将业务方向映射到固定文件名，避免把外部单号用作文件路径。</summary>
    /// <param name="inbound">是否为入库方向。</param>
    /// <returns>用于内置版式和用户副本的统一文件名。</returns>
    private static string FileName(bool inbound) => inbound ? "Receipt.artsreport.json" : "Issue.artsreport.json";
}

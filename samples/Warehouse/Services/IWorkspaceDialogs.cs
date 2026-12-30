using Demo.Warehouse.ViewModels;

namespace Demo.Warehouse.Services;

/// <summary>由桌面视图提供模态交互，业务流程不依赖窗口实例。</summary>
internal interface IWorkspaceDialogs
{
    /// <summary>显示单据录入窗口，确认结果可从视图模型读取。</summary>
    /// <param name="entry">本次录入的草稿。</param>
    void Edit(EntryViewModel entry);

    /// <summary>显示连接配置，允许另建或选择现有业务库。</summary>
    /// <param name="settings">当前会话对应的连接配置。</param>
    void Configure(ConnectionViewModel settings);

    /// <summary>选择一个现有库或未占用的新库路径。</summary>
    /// <param name="create">新建时为真。</param>
    /// <returns>用户选中的文件路径，取消时为空。</returns>
    string? DatabaseFile(bool create);

    /// <summary>指定导出路径并由系统对话框处理同名文件确认。</summary>
    /// <param name="name">建议文件名。</param>
    /// <param name="extension">不含点的文件后缀。</param>
    /// <returns>用户确认的完整路径，取消时为空。</returns>
    string? ExportFile(string name, string extension);

    /// <summary>恢复出厂模板前二次确认。</summary>
    /// <param name="title">将被恢复的单据类型。</param>
    /// <returns>仅在明确同意后返回真。</returns>
    bool ConfirmReset(string title);

    /// <summary>显示本次失败原因，便于核对模板和数据。</summary>
    /// <param name="message">面向操作员的错误提示。</param>
    void ShowError(string message);
}

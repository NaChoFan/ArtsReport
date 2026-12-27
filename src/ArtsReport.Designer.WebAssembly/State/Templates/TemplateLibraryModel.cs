using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.State.Templates;

/// <summary>单文档模板库。列表的刷新、发布和历史浏览均不得抬高正在编辑的基准版本。</summary>
internal sealed class TemplateLibraryModel(IJSRuntime browser, TemplateServerInfo info)
{
    /// <summary>服务端要求管理权限时允许主动登出。</summary>
    internal bool RequiresToken => info.RequiresToken;

    /// <summary>只有服务端成功返回列表后才确认身份。</summary>
    internal bool NeedsToken { get; private set; } = info.RequiresToken;

    /// <summary>用户本次输入的令牌，发出验证后清空。</summary>
    internal string Token { get; set; } = "";

    /// <summary>编辑器绑定的最新成功打开或保存的快照。</summary>
    internal ServerTemplate? Current { get; set; }

    /// <summary>若已针对某编码打开历史，保留进入历史时的版本作为恢复基准。</summary>
    internal ServerTemplate? History { get; private set; }

    /// <summary>只按用户输入在当前列表中查找，不发送到服务器。</summary>
    internal string Query { get; set; } = "";

    /// <summary>另存或编辑信息时的独立表单，取消或失败不会修改当前绑定。</summary>
    internal ServerTemplate? Draft { get; set; }

    /// <summary>从画布绑定而非搜索结果复制信息，保留载入时的编码、格式和版本，禁止跨模板提交。</summary>
    internal void EditCurrent()
    {
        if (Current is not { } current) return;
        Error = null;
        Draft = new ServerTemplate
        {
            Name = current.Name, Category = current.Category, Code = current.Code,
            Version = current.Version, FileName = current.FileName
        };
    }

    /// <summary>用户可见的错误，保留输入以便修改或重试。</summary>
    internal string? Error { get; set; }

    /// <summary>按名称、分类、编码组合筛选，历史视图显示所有已保存的版本。</summary>
    internal IEnumerable<ServerTemplate> Visible => History is not null || string.IsNullOrWhiteSpace(Query) ? _rows :
        _rows.Where(item => $"{item.Name} {item.Code} {item.Category}".Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase));

    private ServerTemplate[] _rows = [];

    /// <summary>每次打开列表重新读取服务器快照；重置本次对话框内容，保留搜索词。</summary>
    /// <param name="authenticate">是否使用当前输入框的令牌重新验证。</param>
    internal async Task RefreshAsync(bool authenticate = false)
    {
        string? token = authenticate ? Token.Trim() : null;
        Token = "";
        if (authenticate && string.IsNullOrEmpty(token)) throw new InvalidOperationException("请输入访问令牌。");
        ServerTemplate[] rows = await browser.InvokeAsync<ServerTemplate[]>("artsReportLibrary.list", token);
        _rows = rows;
        NeedsToken = false;
        Draft = null;
        History = null;
    }

    /// <summary>退出登录或服务端拒绝时清除会话信息，保留画布与编辑基准。</summary>
    internal async Task SignOutAsync()
    {
        NeedsToken = true;
        Token = "";
        _rows = [];
        History = null;
        await browser.InvokeVoidAsync("artsReportLibrary.signOut");
    }

    /// <summary>查看服务端历史，恢复只生成未提交的编辑副本。</summary>
    /// <param name="item">所选模板列表快照。</param>
    internal async Task ViewHistoryAsync(ServerTemplate item)
    {
        _rows = await browser.InvokeAsync<ServerTemplate[]>("artsReportLibrary.history", item.Code);
        History = item;
    }

    /// <summary>下载指定模板，验证身份和格式后再交给设计器。</summary>
    /// <param name="code">业务编码。</param>
    /// <param name="version">历史版本号，零表示最新。</param>
    /// <returns>包含正文和版本的详情。</returns>
    internal async Task<ServerTemplate> ReadAsync(string code, int version)
    {
        var item = await browser.InvokeAsync<ServerTemplate>("artsReportLibrary.get", code, version);
        if (!item.Matches(code) || item.Version <= 0 || (version > 0 && version != item.Version) || string.IsNullOrWhiteSpace(item.Content))
            throw new InvalidOperationException("模板编号、版本或正文无效，已保留原报表。");
        return item;
    }

    /// <summary>提交快照并检查保存回执。新建版本必须使用零作为基准，冲突不自动重试。</summary>
    /// <param name="target">保存时捕获的模板身份与预期版本。</param>
    /// <param name="content">按原格式写出的正文。</param>
    /// <returns>用于下一次保存的新版本。</returns>
    internal async Task<ServerTemplate> SaveAsync(ServerTemplate target, string content)
    {
        var result = await browser.InvokeAsync<ServerTemplate>("artsReportLibrary.save", target.Code.Trim(),
            target.Name.Trim(), target.Category?.Trim() ?? "", content, target.FileName, target.Version);
        if (!result.Matches(target.Code.Trim()) || result.Version <= target.Version || string.IsNullOrWhiteSpace(result.FileName))
            throw new InvalidOperationException("服务器未确认新版本，请刷新模板库核对。");
        return result;
    }

    /// <summary>仅发布用户选定的已保存版本，不把未提交的画布内容一并发布。</summary>
    /// <param name="item">选中行的业务编号与版本。</param>
    internal async Task PublishAsync(ServerTemplate item)
    {
        var result = await browser.InvokeAsync<ServerTemplate>("artsReportLibrary.publish", item.Code, item.Version);
        if (!result.Matches(item.Code) || result.PublishedVersion != item.Version)
            throw new InvalidOperationException("发布回执与所选版本不符，请刷新模板库核对。");
        item.PublishedVersion = result.PublishedVersion;
        if (Current?.Matches(item.Code) == true) Current.PublishedVersion = result.PublishedVersion;
    }

    /// <summary>删除时同样校验版本，正在编辑的同名文档保留在画布并解除绑定。</summary>
    /// <param name="item">待删除的列表条目。</param>
    internal async Task DeleteAsync(ServerTemplate item)
    {
        await browser.InvokeVoidAsync("artsReportLibrary.remove", item.Code, item.Version);
        _rows = _rows.Where(row => !row.Matches(item.Code)).ToArray();
    }
}

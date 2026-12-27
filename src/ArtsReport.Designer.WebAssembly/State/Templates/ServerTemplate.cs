namespace ArtsReport.Designer.WebAssembly.State.Templates;

/// <summary>服务端模板或历史版本的快照。列表不返回文件正文。</summary>
internal sealed class ServerTemplate
{
    /// <summary>所属应用内不区分大小写的业务编码。</summary>
    public string Code { get; set; } = "";

    /// <summary>模板库展示名称，与报表标题独立。</summary>
    public string Name { get; set; } = "";

    /// <summary>模板分类，空值显示为未分类。</summary>
    public string? Category { get; set; }

    /// <summary>保存时用于并发检查的草稿版本。</summary>
    public int Version { get; set; }

    /// <summary>当前打印使用的版本号，零表示尚未发布。</summary>
    public int PublishedVersion { get; set; }

    /// <summary>模板最后修改时间，按用户时区展示。</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>随详情返回的格式提示名，不能作为磁盘路径使用。</summary>
    public string FileName { get; set; } = "";

    /// <summary>仅打开具体版本时读取的模板正文。</summary>
    public string Content { get; set; } = "";

    /// <summary>用于提示草稿和业务打印使用的版本是否一致。</summary>
    internal string Publication => PublishedVersion == 0 ? "未发布" :
        PublishedVersion == Version ? "已发布" : $"已发布 v{PublishedVersion}";

    /// <summary>按服务端的编码规则比较业务身份，不使用显示名称。</summary>
    /// <param name="code">待匹配的业务编码。</param>
    /// <returns>是否属于同一份模板。</returns>
    internal bool Matches(string code) => string.Equals(code, Code, StringComparison.OrdinalIgnoreCase);
}

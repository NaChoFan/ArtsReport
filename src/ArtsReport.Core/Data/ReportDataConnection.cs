using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>表示模板中声明的数据连接；宿主仍负责决定是否信任并实际创建连接。</summary>
public sealed class ReportDataConnection
{
    /// <summary>获取或设置连接名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置设计器显示别名；为空时显示连接名称。</summary>
    public string? Alias { get; set; }

    /// <summary>获取或设置连接是否在 FastReport Dictionary 中启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>获取或设置宿主注册数据连接时使用的引用名称。</summary>
    public string? ReferenceName { get; set; }

    /// <summary>获取或设置连接提供程序标识，例如 MsSqlDataConnection 或 SQLiteDataConnection。</summary>
    public string Provider { get; set; } = "DataConnectionBase";

    /// <summary>获取或设置连接字符串。设计器不得在未经授权时主动连接。</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>获取或设置连接字符串表达式，可引用报表参数。</summary>
    public string? ConnectionStringExpression { get; set; }

    /// <summary>获取或设置连接打开前是否显示登录提示；为空表示沿用 Provider 默认值。</summary>
    public bool? LoginPrompt { get; set; }

    /// <summary>获取或设置数据库命令超时秒数；为空表示沿用 Provider 默认值。</summary>
    public int? CommandTimeout { get; set; }

    /// <summary>获取或设置连接是否允许枚举存储过程；为空表示沿用 Provider 默认值。</summary>
    public bool? CanContainProcedures { get; set; }

    /// <summary>
    /// 获取或设置 Provider 插件声明的其他 FRX 属性。键为原始属性名，值保持原始文本，
    /// 用于兼容当前版本尚不认识的商业版或第三方连接插件配置。
    /// </summary>
    [XmlIgnore]
    public Dictionary<string, string> ProviderOptions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取或设置供 XML 模板序列化使用的 Provider 扩展属性键值列表。</summary>
    [JsonIgnore]
    [XmlArray("ProviderOptions")]
    [XmlArrayItem("Option")]
    public ReportDataConnectionOption[] ProviderOptionItems
    {
        get => ProviderOptions.OrderBy(option => option.Key, StringComparer.OrdinalIgnoreCase).Select(option => new ReportDataConnectionOption { Name = option.Key, Value = option.Value }).ToArray();
        set => ProviderOptions = (value ?? []).Where(option => !string.IsNullOrWhiteSpace(option.Name)).GroupBy(option => option.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.Last().Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>表示 XML 模板中的单个 Provider 扩展属性键值。</summary>
public sealed class ReportDataConnectionOption
{
    /// <summary>获取或设置 Provider 属性名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置 Provider 属性原始文本值。</summary>
    public string? Value { get; set; }
}

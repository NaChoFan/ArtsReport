namespace ArtsReport.Web.Protocol;

/// <summary>列名独立传输，避免零行表丢失结构。</summary>
internal sealed class TableInput
{
    /// <summary>保持注册顺序的列名。</summary>
    public string[] Columns { get; set; } = Array.Empty<string>();
    /// <summary>每行字段顺序与列名一一对应，数据库空值用 null 传递。</summary>
    public object?[][] Rows { get; set; } = Array.Empty<object?[]>();
}

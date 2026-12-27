using ArtsReport.Data.Greenplum;

namespace ArtsReport.Designer.WebAssembly.State.Queries;

/// <summary>查询编辑器中的单列投影及过滤设置，未提交时独立于报表模型。</summary>
internal sealed class GreenplumColumnDraft
{
    /// <summary>获取或设置数据库列原名，区分大小写。</summary>
    internal string Name { get; set; } = "";

    /// <summary>获取或设置许可清单中的标量类型。</summary>
    internal string Type { get; set; } = "String";

    /// <summary>获取或设置是否输出该列，未输出列仍可用于筛选和排序。</summary>
    internal bool Selected { get; set; } = true;

    /// <summary>获取或设置比较操作，空表示不筛选该列。</summary>
    internal GreenplumComparison? Comparison { get; set; }

    /// <summary>获取或设置由宿主绑定的参数完整名称，不填写实际数据。</summary>
    internal string Parameter { get; set; } = "";

    /// <summary>获取当前比较操作是否需要绑定一个值。</summary>
    internal bool NeedsParameter => Comparison is not (null or GreenplumComparison.IsNull or GreenplumComparison.IsNotNull);
}

using ArtsReport.Data.Greenplum;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>在设计器中一次提交只含元数据的 Greenplum 查询，实际执行权限由服务端独立核验。</summary>
public sealed partial class DesignerState
{
    /// <summary>预检连接和数据源名称，单次写入撤销栈。已有同名连接可能包含凭据，因此不自动复用。</summary>
    /// <param name="query">按设计器草稿生成的受控查询。</param>
    /// <returns>成功返回空字符串，失败返回可直接显示的说明且不修改模板。</returns>
    internal string AddGreenplumQuery(GreenplumQuery query)
    {
        if (IsBusy) return "报表正在处理中，请稍后重试。";
        if (Report.DataConnections.Any(c => string.Equals(c.Name, query.ConnectionName, StringComparison.OrdinalIgnoreCase)))
            return "连接名称已存在，请使用新名称。";
        if (Report.DataSources.Any(s => string.Equals(s.Name, query.SourceName, StringComparison.OrdinalIgnoreCase)))
            return "数据源名称已存在，请使用新名称。";
        var connection = query.CreateConnection();
        var source = query.CreateDataSource();
        CaptureEditSnapshot();
        Report.DataConnections.Add(connection);
        Report.DataSources.Add(source);
        MarkChanged();
        return string.Empty;
    }
}

using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Designer.WebAssembly.Components;

/// <summary>承载报表设置，并按模板校验问题导航到对应的编辑页签。</summary>
public partial class ReportSettingsDialog
{
    /// <summary>判断非画布问题是否属于设置窗口已有的编辑区域。</summary>
    /// <param name="issue">当前模板的校验问题。</param>
    /// <returns>可用设置窗口处理的数据源、连接、关系或样式问题返回真。</returns>
    internal static bool CanLocateIssue(ReportValidationIssue issue) =>
        issue.Path.StartsWith("数据源/", StringComparison.Ordinal) || issue.Path.StartsWith("数据连接/", StringComparison.Ordinal) ||
        issue.Path.StartsWith("数据关系/", StringComparison.Ordinal) || issue.Path.StartsWith("样式/", StringComparison.Ordinal);

    /// <summary>选择问题所属页签。仅匹配当前清单中的完整名称，不按斜杠截断合法名称或发起试运行。</summary>
    /// <param name="issue">由当前设置项产生的模板问题。</param>
    /// <returns>等待普通设置窗口显示，不进入向导的数据草稿流程。</returns>
    internal Task OpenForIssueAsync(ReportValidationIssue issue)
    {
        if (_fromWizard || !CanLocateIssue(issue)) return Task.CompletedTask;
        _activeSection = SettingsSection.Data;
        if (issue.Path.StartsWith("数据源/", StringComparison.Ordinal))
        {
            _dataTab = DataSubTab.Sources;
            var source = State.Report.DataSources
                .Where(item => issue.Path == $"数据源/{item.Name}" ||
                    issue.Path.StartsWith($"数据源/{item.Name}/参数/", StringComparison.Ordinal) || issue.Path == $"数据源/{item.Name}/参数")
                .OrderByDescending(item => item.Name.Length).FirstOrDefault();
            ResetSqlSelection(source?.Name);
        }
        else if (issue.Path.StartsWith("数据连接/", StringComparison.Ordinal))
        {
            _dataTab = DataSubTab.Connections;
            _selectedConnectionName = State.Report.DataConnections.FirstOrDefault(item => issue.Path == $"数据连接/{item.Name}")?.Name;
        }
        else if (issue.Path.StartsWith("数据关系/", StringComparison.Ordinal))
        {
            _dataTab = DataSubTab.Relations;
        }
        else
        {
            _activeSection = SettingsSection.Styles;
            _selectedStyleName = State.Report.Styles.FirstOrDefault(item => issue.Path == $"样式/{item.Name}")?.Name;
        }
        return OpenAsync();
    }
}

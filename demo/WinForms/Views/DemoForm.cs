using System.Diagnostics;
using Demo.Examples.Catalog;
using Demo.WinForms.Models;
using Demo.WinForms.Services;

namespace Demo.WinForms.Views;

/// <summary>
/// WinForms 交互式 API 演示台主窗体，仅负责交互绑定与展示；报表调用逻辑独立保存在 <c>Examples/DesktopReportExamples.cs</c> 与 <c>Examples/</c> 各场景类中。
/// </summary>
public partial class DemoForm : Form
{
    private readonly IWinFormsShellService _shell;
    private readonly IReadOnlyList<ExampleDescriptor> _allExamples;
    private readonly CancellationTokenSource _closing = new();

    private ExampleDescriptor? _selectedExample;
    private string? _savedFilePath;
    private int _selectionVersion;
    private bool _isInitializing;

    /// <summary>
    /// 使用默认 WinForms 系统交互服务初始化演示台主窗体。
    /// </summary>
    public DemoForm()
        : this(null)
    {
    }

    /// <summary>
    /// 使用指定交互服务初始化演示台主窗体（支持自动化验证注入无界面实现）。
    /// </summary>
    /// <param name="shell">可选系统对话框与剪贴板服务；为空时自动创建 <see cref="WinFormsShellService"/>。</param>
    public DemoForm(IWinFormsShellService? shell)
    {
        InitializeComponent();
        _shell = shell ?? new WinFormsShellService(this);
        _allExamples = DesktopExampleCatalogFactory.Create(_shell);

        LoadCatalogIntoControls();
    }

    /// <summary>
    /// 获取当前加载的全部示例数量（供自动化自检读取）。
    /// </summary>
    public int ExampleCount => _allExamples.Count;

    /// <summary>
    /// 获取当前选中的示例描述符。
    /// </summary>
    public ExampleDescriptor? SelectedExample => _selectedExample;

    /// <summary>
    /// 获取当前源码展示区文本。
    /// </summary>
    public string DisplayedSourceCode => sourceBox.Text;

    /// <summary>
    /// 获取当前结果日志区文本。
    /// </summary>
    public string DisplayedResultLog => resultBox.Text;

    /// <summary>
    /// 按唯一 ID 选中示例（供自动化自检定位）。
    /// </summary>
    /// <param name="exampleId">示例唯一标识。</param>
    /// <returns>选中成功返回 <see langword="true"/>。</returns>
    public bool SelectExampleById(string exampleId)
    {
        ExampleDescriptor? match = _allExamples.FirstOrDefault(item =>
            string.Equals(item.Id, exampleId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        exampleListBox.SelectedItem = match;
        return true;
    }

    /// <summary>
    /// 执行当前选中的示例并返回结果摘要（供按钮与自动化验证复用）。
    /// </summary>
    /// <returns>执行完成任务。</returns>
    public async Task ExecuteSelectedExampleAsync()
    {
        ExampleDescriptor? example = _selectedExample;
        if (example is null)
        {
            return;
        }

        int runVersion = ++_selectionVersion;
        SetRunningState(true, $"正在执行：{example.Title}…");
        UpdateSavedFilePath(null);

        Dictionary<string, string> arguments = CollectParameterValues(example);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            ExampleExecutionResult result = await example.ExecuteAsync(arguments, _closing.Token);
            stopwatch.Stop();

            if (IsDisposed || runVersion != _selectionVersion)
            {
                return;
            }

            statusBadgeLabel.Text = "执行成功";
            statusMessageLabel.Text = $"{result.Summary}（耗时 {stopwatch.ElapsedMilliseconds} ms）";
            resultBox.Text = string.IsNullOrWhiteSpace(result.DetailLog) ? result.Summary : result.DetailLog;
            UpdateSavedFilePath(result.SavedFilePath);
            bottomTabs.SelectedTab = resultTab;
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && runVersion == _selectionVersion)
            {
                statusBadgeLabel.Text = "已取消";
                statusMessageLabel.Text = "操作已取消。";
                resultBox.Text = "操作已取消。";
            }
        }
        catch (Exception error)
        {
            if (!IsDisposed && runVersion == _selectionVersion)
            {
                statusBadgeLabel.Text = "执行失败";
                statusMessageLabel.Text = error.Message;
                resultBox.Text = error.ToString();
                bottomTabs.SelectedTab = resultTab;
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                SetRunningState(false);
            }
        }
    }

    /// <summary>
    /// 初始化顶部分类下拉框并填充左侧导航列表。
    /// </summary>
    private void LoadCatalogIntoControls()
    {
        _isInitializing = true;
        try
        {
            catalogCountLabel.Text = $"共 {_allExamples.Count} 个可运行 API 场景";
            categoryCombo.Items.Clear();
            categoryCombo.Items.Add(new CategoryFilterItem
            {
                Category = null,
                DisplayText = $"全部分类（{_allExamples.Count}）"
            });

            foreach (IGrouping<ExampleCategory, ExampleDescriptor> group in _allExamples.GroupBy(item => item.Category))
            {
                categoryCombo.Items.Add(new CategoryFilterItem
                {
                    Category = group.Key,
                    DisplayText = $"{ExampleCategoryInfo.GetDisplayName(group.Key)}（{group.Count()}）"
                });
            }

            categoryCombo.SelectedIndex = 0;
        }
        finally
        {
            _isInitializing = false;
        }

        RefreshFilteredList();
    }

    /// <summary>
    /// 响应搜索词或分类下拉变化，刷新左侧示例列表。
    /// </summary>
    private void FilterCriteriaChanged(object? sender, EventArgs e)
    {
        if (!_isInitializing)
        {
            RefreshFilteredList();
        }
    }

    /// <summary>
    /// 按当前分类与搜索关键词筛选左侧示例列表，并保持合理默认选中项。
    /// </summary>
    private void RefreshFilteredList()
    {
        ExampleDescriptor? previous = _selectedExample;
        var filter = categoryCombo.SelectedItem as CategoryFilterItem;
        string keyword = searchBox.Text;

        exampleListBox.BeginUpdate();
        try
        {
            exampleListBox.Items.Clear();
            foreach (ExampleDescriptor item in _allExamples)
            {
                if (filter?.Category is { } category && item.Category != category)
                {
                    continue;
                }

                if (!item.MatchesKeyword(keyword))
                {
                    continue;
                }

                exampleListBox.Items.Add(item);
            }
        }
        finally
        {
            exampleListBox.EndUpdate();
        }

        if (previous is not null && exampleListBox.Items.Contains(previous))
        {
            exampleListBox.SelectedItem = previous;
        }
        else if (exampleListBox.Items.Count > 0)
        {
            exampleListBox.SelectedIndex = 0;
        }
        else
        {
            DisplaySelectedExample(null);
        }
    }

    /// <summary>
    /// 选中左侧列表项时刷新右侧说明、参数表与真实源码，不自动触发任何运行副作用。
    /// </summary>
    private void ExampleSelectionChanged(object? sender, EventArgs e)
    {
        DisplaySelectedExample(exampleListBox.SelectedItem as ExampleDescriptor);
    }

    /// <summary>
    /// 将指定示例的概览信息、参数表格与源码展示到右侧工作区。
    /// </summary>
    /// <param name="example">当前选中的示例描述符。</param>
    private void DisplaySelectedExample(ExampleDescriptor? example)
    {
        _selectionVersion++;
        _selectedExample = example;
        UpdateSavedFilePath(null);
        resultBox.Text = string.Empty;

        if (example is null)
        {
            selectedCategoryLabel.Text = string.Empty;
            selectedTitleLabel.Text = "没有匹配的示例";
            apiSignatureBox.Text = "—";
            summaryLabel.Text = "请调整搜索关键词或切换分类。";
            effectLabel.Text = string.Empty;
            sourceFileLabel.Text = "—";
            sourceBox.Text = string.Empty;
            paramsGrid.Rows.Clear();
            paramsGrid.Visible = false;
            noParamsLabel.Visible = true;
            runButton.Enabled = false;
            resetParamsButton.Visible = false;
            return;
        }

        selectedCategoryLabel.Text = example.CategoryDisplayName;
        selectedTitleLabel.Text = example.Title;
        apiSignatureBox.Text = example.ApiSignature;
        summaryLabel.Text = example.Summary;
        effectLabel.Text = example.ExpectedEffect;
        sourceFileLabel.Text = $"真实编译文件：{example.SourceFileDisplayName}";
        sourceBox.Text = example.ReadSource();

        PopulateParameterGrid(example);

        runButton.Enabled = true;
        resetParamsButton.Visible = example.Parameters.Count > 0;
        statusBadgeLabel.Text = "待运行";
        statusMessageLabel.Text = "已加载说明与真实编译源码。可修改上方参数后点击“运行示例”。";
        bottomTabs.SelectedTab = sourceTab;
    }

    /// <summary>
    /// 根据示例的参数规格填充参数编辑表格，为枚举和布尔类型自动配置下拉选择单元格。
    /// </summary>
    /// <param name="example">当前示例描述符。</param>
    private void PopulateParameterGrid(ExampleDescriptor example)
    {
        paramsGrid.Rows.Clear();
        bool hasParams = example.Parameters.Count > 0;
        paramsGrid.Visible = hasParams;
        noParamsLabel.Visible = !hasParams;

        foreach (ExampleParameterSpec spec in example.Parameters)
        {
            int rowIndex = paramsGrid.Rows.Add(
                $"{spec.Name}（{spec.DisplayName}）",
                spec.TypeName,
                spec.Required ? "必填" : "可选",
                spec.Description,
                spec.DefaultValue);

            DataGridViewRow row = paramsGrid.Rows[rowIndex];
            row.Tag = spec;

            if (spec.Kind == ExampleParameterKind.Choice && spec.AllowedValues.Count > 0)
            {
                var comboCell = new DataGridViewComboBoxCell();
                foreach (string option in spec.AllowedValues)
                {
                    comboCell.Items.Add(option);
                }

                comboCell.Value = spec.DefaultValue;
                row.Cells["ParamValue"] = comboCell;
            }
            else if (spec.Kind == ExampleParameterKind.Boolean)
            {
                var boolCombo = new DataGridViewComboBoxCell();
                boolCombo.Items.Add("true");
                boolCombo.Items.Add("false");
                boolCombo.Value = spec.DefaultValue.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
                row.Cells["ParamValue"] = boolCombo;
            }

            row.Cells["ParamValue"].ReadOnly = !spec.IsEditable;
        }
    }

    /// <summary>
    /// 从参数编辑表格收集当前所有参数值。
    /// </summary>
    /// <param name="example">当前示例描述符。</param>
    /// <returns>键为 C# 参数名的参数字典。</returns>
    private Dictionary<string, string> CollectParameterValues(ExampleDescriptor example)
    {
        paramsGrid.EndEdit();
        Dictionary<string, string> values = example.CreateDefaultArguments();

        foreach (DataGridViewRow row in paramsGrid.Rows)
        {
            if (row.Tag is ExampleParameterSpec spec)
            {
                values[spec.Name] = Convert.ToString(row.Cells["ParamValue"].Value) ?? spec.DefaultValue;
            }
        }

        return values;
    }

    /// <summary>
    /// 点击“运行示例”按钮时执行当前选中示例。
    /// </summary>
    private async void RunButton_Click(object? sender, EventArgs e)
    {
        await ExecuteSelectedExampleAsync();
    }

    /// <summary>
    /// 点击“恢复默认参数”按钮时重置参数表格为规格默认值。
    /// </summary>
    private void ResetParamsButton_Click(object? sender, EventArgs e)
    {
        if (_selectedExample is null)
        {
            return;
        }

        PopulateParameterGrid(_selectedExample);
        statusMessageLabel.Text = "已恢复默认参数。";
    }

    /// <summary>
    /// 点击“一键复制源码”按钮时将当前源码写入系统剪贴板。
    /// </summary>
    private async void CopySourceButton_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(sourceBox.Text))
        {
            return;
        }

        _shell.CopyText(sourceBox.Text);
        copySourceButton.Text = "已复制源码";
        await Task.Delay(1500);
        if (!IsDisposed)
        {
            copySourceButton.Text = "一键复制源码";
        }
    }

    /// <summary>
    /// 打开最近生成的产物文件。
    /// </summary>
    private void OpenFileButton_Click(object? sender, EventArgs e)
    {
        if (_savedFilePath is not null)
        {
            _shell.OpenFile(_savedFilePath);
        }
    }

    /// <summary>
    /// 在资源管理器中定位最近生成的产物文件目录。
    /// </summary>
    private void OpenFolderButton_Click(object? sender, EventArgs e)
    {
        if (_savedFilePath is not null)
        {
            _shell.OpenContainingFolder(_savedFilePath);
        }
    }

    /// <summary>
    /// 更新运行中状态与按钮可用性。
    /// </summary>
    private void SetRunningState(bool running, string? message = null)
    {
        runButton.Enabled = !running && _selectedExample is not null;
        resetParamsButton.Enabled = !running;
        if (running && message is not null)
        {
            statusBadgeLabel.Text = "运行中";
            statusMessageLabel.Text = message;
        }
    }

    /// <summary>
    /// 更新最近保存的产物路径并刷新快捷打开按钮可见性。
    /// </summary>
    private void UpdateSavedFilePath(string? path)
    {
        _savedFilePath = path;
        bool existsFile = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        bool existsDir = existsFile || (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path));
        openFileButton.Visible = existsFile;
        openFolderButton.Visible = existsDir;
    }

    /// <summary>
    /// 窗体关闭时取消尚未结束的报表异步任务。
    /// </summary>
    /// <param name="e">窗体关闭事件参数。</param>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closing.Cancel();
        base.OnFormClosed(e);
    }
}

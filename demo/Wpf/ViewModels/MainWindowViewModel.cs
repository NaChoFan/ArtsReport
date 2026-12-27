using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Demo.Examples.Catalog;
using Demo.Wpf.Services;

namespace Demo.Wpf.ViewModels;

/// <summary>
/// WPF 交互式 API 演示台主窗口视图模型，协调分类搜索、参数在线编辑、源码复制、示例运行与产物打开。
/// </summary>
public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IReadOnlyList<ExampleDescriptor> _allExamples;
    private readonly IDesktopShellService _shell;
    private readonly Func<CancellationToken> _getCancellationToken;

    private CategoryFilterItem? _selectedCategory;
    private string _searchText = string.Empty;
    private ExampleDescriptor? _selectedExample;
    private string _selectedSourceCode = string.Empty;
    private string _statusBadge = "待运行";
    private string _statusMessage = "请查看当前方法的用途、参数与源码，点击“运行示例”验证实际效果。";
    private string _elapsedText = string.Empty;
    private string _resultLog = string.Empty;
    private string? _savedFilePath;
    private string _copyButtonText = "一键复制源码";
    private int _selectedTabIndex;
    private bool _isRunning;
    private int _selectionVersion;

    /// <summary>
    /// 创建 WPF 演示台主视图模型，加载全量示例并默认选中首条核心预览场景。
    /// </summary>
    /// <param name="shell">系统交互服务（对话框、剪贴板、打开文件）。</param>
    /// <param name="getCancellationToken">获取窗口级取消令牌的委托。</param>
    public MainWindowViewModel(IDesktopShellService shell, Func<CancellationToken> getCancellationToken)
    {
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _getCancellationToken = getCancellationToken ?? throw new ArgumentNullException(nameof(getCancellationToken));
        _allExamples = DesktopExampleCatalogFactory.Create(shell);

        CategoryFilters = BuildCategoryFilters(_allExamples);
        FilteredExamples = new ObservableCollection<ExampleDescriptor>();
        ParameterInputs = new ObservableCollection<ParameterInputViewModel>();

        RunExampleCommand = new AsyncRelayCommand(RunSelectedExampleAsync, () => SelectedExample is not null && !IsRunning);
        ResetParametersCommand = new RelayCommand(ResetParameters, () => HasParameters && !IsRunning);
        CopySourceCommand = new AsyncRelayCommand(CopySourceAsync, () => !string.IsNullOrEmpty(SelectedSourceCode));
        OpenOutputFileCommand = new RelayCommand(OpenSavedFile, () => CanOpenOutputFile);
        OpenOutputFolderCommand = new RelayCommand(OpenSavedFolder, () => CanOpenOutputFolder);

        _selectedCategory = CategoryFilters[0];
        ApplyFilter();
        SelectedExample = FilteredExamples.FirstOrDefault();
    }

    /// <summary>
    /// 获取顶部分类筛选下拉项集合。
    /// </summary>
    public IReadOnlyList<CategoryFilterItem> CategoryFilters { get; }

    /// <summary>
    /// 获取按分类和搜索关键词过滤后的左侧示例列表。
    /// </summary>
    public ObservableCollection<ExampleDescriptor> FilteredExamples { get; }

    /// <summary>
    /// 获取当前选中示例的参数说明与在线编辑项集合。
    /// </summary>
    public ObservableCollection<ParameterInputViewModel> ParameterInputs { get; }

    /// <summary>
    /// 获取示例总数说明文案。
    /// </summary>
    public string CatalogCountText => $"共 {_allExamples.Count} 个可运行 API 场景（桌面窗口 + 全功能离线示例）";

    /// <summary>
    /// 获取或设置当前选中的分类筛选项。
    /// </summary>
    public CategoryFilterItem? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>
    /// 获取或设置左侧导航搜索关键词。
    /// </summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>
    /// 获取或设置当前选中的示例；切换时仅刷新说明、参数与源码，绝不自动触发运行副作用。
    /// </summary>
    public ExampleDescriptor? SelectedExample
    {
        get => _selectedExample;
        set
        {
            if (!SetProperty(ref _selectedExample, value))
            {
                return;
            }

            OnSelectedExampleChanged(value);
        }
    }

    /// <summary>
    /// 获取当前示例的分类中文名。
    /// </summary>
    public string SelectedCategoryName => SelectedExample?.CategoryDisplayName ?? string.Empty;

    /// <summary>
    /// 获取当前示例标题。
    /// </summary>
    public string SelectedTitle => SelectedExample?.Title ?? "请从左侧选择一个示例";

    /// <summary>
    /// 获取当前示例的核心产品 API 签名。
    /// </summary>
    public string SelectedApiSignature => SelectedExample?.ApiSignature ?? "—";

    /// <summary>
    /// 获取“这个方法是干啥的”中文说明。
    /// </summary>
    public string SelectedSummary => SelectedExample?.Summary ?? string.Empty;

    /// <summary>
    /// 获取“调用后会有什么效果”的预期说明。
    /// </summary>
    public string SelectedExpectedEffect => SelectedExample?.ExpectedEffect ?? string.Empty;

    /// <summary>
    /// 获取当前示例对应的真实编译源码相对路径。
    /// </summary>
    public string SelectedSourceFileName => SelectedExample is null ? "—" : $"真实编译文件：{SelectedExample.SourceFileDisplayName}";

    /// <summary>
    /// 获取当前示例的完整可复制 C# 源码正文。
    /// </summary>
    public string SelectedSourceCode
    {
        get => _selectedSourceCode;
        private set
        {
            if (SetProperty(ref _selectedSourceCode, value))
            {
                CopySourceCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// 获取当前示例是否包含输入参数。
    /// </summary>
    public bool HasParameters => ParameterInputs.Count > 0;

    /// <summary>
    /// 获取当前示例是否无需额外输入参数（用于在界面显示友好提示）。
    /// </summary>
    public bool HasNoParameters => ParameterInputs.Count == 0;

    /// <summary>
    /// 获取或设置当前下方页签索引（0 = 可复制源码，1 = 运行结果与产物）。
    /// </summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    /// <summary>
    /// 获取当前执行状态徽章文案（待运行 / 运行中 / 执行成功 / 执行失败）。
    /// </summary>
    public string StatusBadge
    {
        get => _statusBadge;
        private set => SetProperty(ref _statusBadge, value);
    }

    /// <summary>
    /// 获取当前执行摘要或错误说明。
    /// </summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>
    /// 获取本次运行耗时文本。
    /// </summary>
    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    /// <summary>
    /// 获取结果详情日志正文。
    /// </summary>
    public string ResultLog
    {
        get => _resultLog;
        private set => SetProperty(ref _resultLog, value);
    }

    /// <summary>
    /// 获取最近一次生成的本地文件绝对路径。
    /// </summary>
    public string? SavedFilePath
    {
        get => _savedFilePath;
        private set
        {
            if (SetProperty(ref _savedFilePath, value))
            {
                OnPropertyChanged(nameof(CanOpenOutputFile));
                OnPropertyChanged(nameof(CanOpenOutputFolder));
                OpenOutputFileCommand.RaiseCanExecuteChanged();
                OpenOutputFolderCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// 获取是否可以直接用默认程序打开最近生成的产物文件。
    /// </summary>
    public bool CanOpenOutputFile => !string.IsNullOrWhiteSpace(SavedFilePath) && File.Exists(SavedFilePath);

    /// <summary>
    /// 获取是否可以打开最近生成产物所在的目录。
    /// </summary>
    public bool CanOpenOutputFolder => !string.IsNullOrWhiteSpace(SavedFilePath)
        && (File.Exists(SavedFilePath) || Directory.Exists(SavedFilePath));

    /// <summary>
    /// 获取一键复制按钮的动态文案。
    /// </summary>
    public string CopyButtonText
    {
        get => _copyButtonText;
        private set => SetProperty(ref _copyButtonText, value);
    }

    /// <summary>
    /// 获取当前是否正在执行示例。
    /// </summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RunExampleCommand.RaiseCanExecuteChanged();
                ResetParametersCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// 获取运行当前选中示例的异步命令。
    /// </summary>
    public AsyncRelayCommand RunExampleCommand { get; }

    /// <summary>
    /// 获取恢复当前示例全部默认参数的同步命令。
    /// </summary>
    public RelayCommand ResetParametersCommand { get; }

    /// <summary>
    /// 获取一键复制源码的异步命令。
    /// </summary>
    public AsyncRelayCommand CopySourceCommand { get; }

    /// <summary>
    /// 获取使用系统默认程序打开生成文件的命令。
    /// </summary>
    public RelayCommand OpenOutputFileCommand { get; }

    /// <summary>
    /// 获取在资源管理器中定位生成文件目录的命令。
    /// </summary>
    public RelayCommand OpenOutputFolderCommand { get; }

    /// <summary>
    /// 按唯一 ID 选中示例（供自动化自检脚本定位验证）。
    /// </summary>
    /// <param name="exampleId">示例唯一 ID。</param>
    /// <returns>成功选中返回 <see langword="true"/>。</returns>
    public bool SelectById(string exampleId)
    {
        ExampleDescriptor? match = _allExamples.FirstOrDefault(item =>
            string.Equals(item.Id, exampleId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        SelectedExample = match;
        return true;
    }

    /// <summary>
    /// 响应左侧列表选择变化，刷新元数据属性、重建参数表单并载入对应真实编译源码。
    /// </summary>
    /// <param name="example">新选中的示例描述符。</param>
    private void OnSelectedExampleChanged(ExampleDescriptor? example)
    {
        _selectionVersion++;
        ParameterInputs.Clear();
        SavedFilePath = null;
        ResultLog = string.Empty;
        ElapsedText = string.Empty;

        if (example is not null)
        {
            foreach (ExampleParameterSpec spec in example.Parameters)
            {
                ParameterInputs.Add(new ParameterInputViewModel(spec));
            }

            SelectedSourceCode = example.ReadSource();
            StatusBadge = "待运行";
            StatusMessage = "已加载说明与真实编译源码。可修改上方参数后点击“运行示例”体验效果。";
            SelectedTabIndex = 0;
        }
        else
        {
            SelectedSourceCode = string.Empty;
            StatusBadge = "未选择";
            StatusMessage = "请从左侧列表选择任意示例。";
        }

        OnPropertyChanged(nameof(SelectedCategoryName));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedApiSignature));
        OnPropertyChanged(nameof(SelectedSummary));
        OnPropertyChanged(nameof(SelectedExpectedEffect));
        OnPropertyChanged(nameof(SelectedSourceFileName));
        OnPropertyChanged(nameof(HasParameters));
        OnPropertyChanged(nameof(HasNoParameters));
        RunExampleCommand.RaiseCanExecuteChanged();
        ResetParametersCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// 根据当前分类与搜索关键词刷新左侧导航列表，同时尽可能保持当前选中项。
    /// </summary>
    private void ApplyFilter()
    {
        ExampleDescriptor? previous = SelectedExample;
        FilteredExamples.Clear();

        foreach (ExampleDescriptor item in _allExamples)
        {
            if (SelectedCategory?.Category is { } category && item.Category != category)
            {
                continue;
            }

            if (!item.MatchesKeyword(SearchText))
            {
                continue;
            }

            FilteredExamples.Add(item);
        }

        if (previous is not null && FilteredExamples.Contains(previous))
        {
            SelectedExample = previous;
        }
        else
        {
            SelectedExample = FilteredExamples.FirstOrDefault();
        }
    }

    /// <summary>
    /// 收集当前参数表输入值并执行所选示例，完成后自动更新结果区与产物按钮状态。
    /// </summary>
    private async Task RunSelectedExampleAsync()
    {
        ExampleDescriptor? example = SelectedExample;
        if (example is null)
        {
            return;
        }

        int runVersion = ++_selectionVersion;
        IsRunning = true;
        SavedFilePath = null;
        StatusBadge = "运行中";
        StatusMessage = $"正在执行：{example.Title}…";
        ElapsedText = string.Empty;

        var arguments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ParameterInputViewModel input in ParameterInputs)
        {
            arguments[input.Name] = input.Value;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            ExampleExecutionResult result = await example.ExecuteAsync(arguments, _getCancellationToken());
            stopwatch.Stop();

            if (runVersion != _selectionVersion)
            {
                return;
            }

            StatusBadge = "执行成功";
            StatusMessage = result.Summary;
            ElapsedText = $"耗时 {stopwatch.ElapsedMilliseconds} ms";
            ResultLog = string.IsNullOrWhiteSpace(result.DetailLog) ? result.Summary : result.DetailLog;
            SavedFilePath = result.SavedFilePath;
            SelectedTabIndex = 1;
        }
        catch (OperationCanceledException)
        {
            if (runVersion == _selectionVersion)
            {
                StatusBadge = "已取消";
                StatusMessage = "操作已取消。";
                ResultLog = "操作已取消。";
            }
        }
        catch (Exception error)
        {
            if (runVersion == _selectionVersion)
            {
                StatusBadge = "执行失败";
                StatusMessage = error.Message;
                ResultLog = error.ToString();
                SelectedTabIndex = 1;
            }
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>
    /// 将当前示例的所有参数输入恢复为默认值。
    /// </summary>
    private void ResetParameters()
    {
        foreach (ParameterInputViewModel input in ParameterInputs)
        {
            input.Reset();
        }

        StatusMessage = "已将当前示例的全部参数恢复为默认值。";
    }

    /// <summary>
    /// 复制当前展示的真实源码到系统剪贴板并给出短暂反馈。
    /// </summary>
    private async Task CopySourceAsync()
    {
        if (string.IsNullOrEmpty(SelectedSourceCode))
        {
            return;
        }

        await _shell.CopyTextAsync(SelectedSourceCode);
        CopyButtonText = "已复制源码";
        await Task.Delay(1500);
        CopyButtonText = "一键复制源码";
    }

    /// <summary>
    /// 使用系统默认程序打开最近生成的产物文件。
    /// </summary>
    private void OpenSavedFile()
    {
        if (SavedFilePath is not null)
        {
            _shell.OpenFile(SavedFilePath);
        }
    }

    /// <summary>
    /// 在系统文件资源管理器中打开最近生成产物所在的目录。
    /// </summary>
    private void OpenSavedFolder()
    {
        if (SavedFilePath is not null)
        {
            _shell.OpenContainingFolder(SavedFilePath);
        }
    }

    /// <summary>
    /// 根据全部示例自动构建带数量统计的分类筛选下拉清单。
    /// </summary>
    /// <param name="examples">全量示例清单。</param>
    /// <returns>首个元素为“全部分类”的筛选项集合。</returns>
    private static IReadOnlyList<CategoryFilterItem> BuildCategoryFilters(IReadOnlyList<ExampleDescriptor> examples)
    {
        var list = new List<CategoryFilterItem>
        {
            new() { Category = null, DisplayText = $"全部分类（{examples.Count}）" }
        };

        foreach (IGrouping<ExampleCategory, ExampleDescriptor> group in examples.GroupBy(item => item.Category))
        {
            list.Add(new CategoryFilterItem
            {
                Category = group.Key,
                DisplayText = $"{ExampleCategoryInfo.GetDisplayName(group.Key)}（{group.Count()}）"
            });
        }

        return list;
    }
}

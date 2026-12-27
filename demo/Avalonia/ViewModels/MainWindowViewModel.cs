using System.Collections.ObjectModel;
using System.Diagnostics;
using Demo.Avalonia.Services;
using Demo.Examples.Catalog;

namespace Demo.Avalonia.ViewModels;

/// <summary>
/// Avalonia 跨平台交互式 API 演示台主视图模型，负责分类搜索、参数编辑、源码复制与结果反馈。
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
    /// 创建 Avalonia 演示台主视图模型。
    /// </summary>
    /// <param name="shell">平台交互服务抽象。</param>
    /// <param name="getCancellationToken">获取窗口取消令牌的委托。</param>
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
    /// 获取顶部分类筛选项列表。
    /// </summary>
    public IReadOnlyList<CategoryFilterItem> CategoryFilters { get; }

    /// <summary>
    /// 获取当前过滤后的示例集合。
    /// </summary>
    public ObservableCollection<ExampleDescriptor> FilteredExamples { get; }

    /// <summary>
    /// 获取当前选中示例的参数编辑列表。
    /// </summary>
    public ObservableCollection<ParameterInputViewModel> ParameterInputs { get; }

    /// <summary>
    /// 获取示例总数说明文案。
    /// </summary>
    public string CatalogCountText => $"共 {_allExamples.Count} 个可运行 API 场景（跨平台桌面 + 全功能离线示例）";

    /// <summary>
    /// 获取或设置当前选中的业务分类。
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
    /// 获取或设置导航搜索关键词。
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
    /// 获取或设置当前选中的示例（切换时不自动触发执行副作用）。
    /// </summary>
    public ExampleDescriptor? SelectedExample
    {
        get => _selectedExample;
        set
        {
            if (SetProperty(ref _selectedExample, value))
            {
                OnSelectedExampleChanged(value);
            }
        }
    }

    /// <summary>
    /// 获取当前示例分类中文名。
    /// </summary>
    public string SelectedCategoryName => SelectedExample?.CategoryDisplayName ?? string.Empty;

    /// <summary>
    /// 获取当前示例标题。
    /// </summary>
    public string SelectedTitle => SelectedExample?.Title ?? "请从左侧选择一个示例";

    /// <summary>
    /// 获取当前示例的核心 API 签名。
    /// </summary>
    public string SelectedApiSignature => SelectedExample?.ApiSignature ?? "—";

    /// <summary>
    /// 获取当前示例“干啥的”说明。
    /// </summary>
    public string SelectedSummary => SelectedExample?.Summary ?? string.Empty;

    /// <summary>
    /// 获取当前示例“调用效果”说明。
    /// </summary>
    public string SelectedExpectedEffect => SelectedExample?.ExpectedEffect ?? string.Empty;

    /// <summary>
    /// 获取当前源码相对路径展示文本。
    /// </summary>
    public string SelectedSourceFileName => SelectedExample is null ? "—" : $"真实编译文件：{SelectedExample.SourceFileDisplayName}";

    /// <summary>
    /// 获取当前真实编译源码正文。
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
    /// 获取是否存在输入参数。
    /// </summary>
    public bool HasParameters => ParameterInputs.Count > 0;

    /// <summary>
    /// 获取是否无额外输入参数。
    /// </summary>
    public bool HasNoParameters => ParameterInputs.Count == 0;

    /// <summary>
    /// 获取或设置下方页签索引（0 = 源码，1 = 运行结果）。
    /// </summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    /// <summary>
    /// 获取当前状态徽章文字。
    /// </summary>
    public string StatusBadge
    {
        get => _statusBadge;
        private set => SetProperty(ref _statusBadge, value);
    }

    /// <summary>
    /// 获取状态栏提示消息。
    /// </summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>
    /// 获取耗时展示文案。
    /// </summary>
    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    /// <summary>
    /// 获取详细结果日志。
    /// </summary>
    public string ResultLog
    {
        get => _resultLog;
        private set => SetProperty(ref _resultLog, value);
    }

    /// <summary>
    /// 获取最近生成文件的本地绝对路径。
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
    /// 获取是否可以打开最近生成的产物文件。
    /// </summary>
    public bool CanOpenOutputFile => !string.IsNullOrWhiteSpace(SavedFilePath) && File.Exists(SavedFilePath);

    /// <summary>
    /// 获取是否可以打开产物所在目录。
    /// </summary>
    public bool CanOpenOutputFolder => !string.IsNullOrWhiteSpace(SavedFilePath)
        && (File.Exists(SavedFilePath) || Directory.Exists(SavedFilePath));

    /// <summary>
    /// 获取复制源码按钮文案。
    /// </summary>
    public string CopyButtonText
    {
        get => _copyButtonText;
        private set => SetProperty(ref _copyButtonText, value);
    }

    /// <summary>
    /// 获取是否正在运行中。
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
    /// 获取运行当前示例命令。
    /// </summary>
    public AsyncRelayCommand RunExampleCommand { get; }

    /// <summary>
    /// 获取重置参数命令。
    /// </summary>
    public RelayCommand ResetParametersCommand { get; }

    /// <summary>
    /// 获取复制源码命令。
    /// </summary>
    public AsyncRelayCommand CopySourceCommand { get; }

    /// <summary>
    /// 获取打开生成文件命令。
    /// </summary>
    public RelayCommand OpenOutputFileCommand { get; }

    /// <summary>
    /// 获取打开所在目录命令。
    /// </summary>
    public RelayCommand OpenOutputFolderCommand { get; }

    /// <summary>
    /// 选中示例变更时更新全部说明属性、重建参数行并刷新真实源码。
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
    /// 按分类与关键词刷新左侧示例列表。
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

        SelectedExample = previous is not null && FilteredExamples.Contains(previous)
            ? previous
            : FilteredExamples.FirstOrDefault();
    }

    /// <summary>
    /// 执行当前示例并更新结果日志、耗时及产物打开按钮。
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
    /// 将当前参数恢复为默认值。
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
    /// 复制当前源码至剪贴板。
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
    /// 打开最近生成的产物文件。
    /// </summary>
    private void OpenSavedFile()
    {
        if (SavedFilePath is not null)
        {
            _shell.OpenFile(SavedFilePath);
        }
    }

    /// <summary>
    /// 打开产物所在目录。
    /// </summary>
    private void OpenSavedFolder()
    {
        if (SavedFilePath is not null)
        {
            _shell.OpenContainingFolder(SavedFilePath);
        }
    }

    /// <summary>
    /// 构建分类筛选列表。
    /// </summary>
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

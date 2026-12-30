using ArtsReport.Core;
using ArtsReport.Rendering.Navigation;
using System.Text.RegularExpressions;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private Dictionary<string, (string Name, string Key)> _detailCommands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _expandedDetails = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string>? _currentPreviewInputs;
    private int _interactivePreviewGeneration;

    /// <summary>只登记当次实际显示的展开按钮。HTML 仅携带随机编号，键值始终保留在设计器会话。</summary>
    /// <param name="commands">渲染成功后才能用来响应点击的短期命令表。</param>
    /// <returns>交给当前 HTML 预览的交互选项。</returns>
    private HtmlPreviewInteraction CreateDetailInteraction(Dictionary<string, (string Name, string Key)> commands) =>
        new()
        {
            MatrixDetailCommand = RegisterMatrixDetail,
            DetailCommand = RegisterComponentDetail,
            TextMessages = ReadTextMessages(),
            ChartDetailCommand = RegisterChartDetail,
            ToggleDetailCommand = (name, key) =>
            {
                string token = Guid.NewGuid().ToString("N");
                commands.Add(token, (name, key));
                return token;
            },
        };

    /// <summary>只接受显示对象类型和当前文本的完整消息语句。不会在浏览器编译或执行模板代码。</summary>
    private Dictionary<string, string>? ReadTextMessages()
    {
        if (Report.ScriptCode is not { Length: > 0 and <= 16384 } source ||
            !source.Contains("MessageBox.Show", StringComparison.Ordinal)) return null;
        const string pattern = """
            private\s+void\s+(\w+)\s*\(object\s+sender,\s*EventArgs\s+e\)\s*\{\s*MessageBox\.Show\(\s*"([^"\\\r\n]*)"\s*\+\s*sender\.GetType\(\)\.ToString\(\)\s*\+\s*"([^"\\\r\n]*)"\s*\+\s*"\\r\\n"\s*\+\s*"([^"\\\r\n]*)"\s*\+\s*\(sender\s+as\s+TextObject\)\.Text\s*\);\s*\}
            """;
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(source, pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant))
        {
            var groups = match.Groups;
            var prefix = groups[2].Value + "FastReport.TextObject" + groups[3].Value + "\r\n" + groups[4].Value;
            foreach (var text in EnumerateComponents(Report.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components)).OfType<TextObject>())
                if (text.ScriptEvents.Any(e => e.EventName == "Click" && e.Code == groups[1].Value))
                    messages[text.Name] = prefix;
        }
        return messages;
    }

    /// <summary>响应当前预览的主行开关。丢弃过期、伪造或重复提交的编号，不将选择写入模板或撤销栈。</summary>
    /// <param name="command">当前 HTML 上只用一次的命令编号。</param>
    /// <returns>重新计算表头、明细、小计与分页后的任务。</returns>
    internal async Task ToggleDetailAsync(string command)
    {
        if (IsBusy || PreviewHtml is null || !_detailCommands.Remove(command, out var target)) return;
        if (!_expandedDetails.TryGetValue(target.Name, out var keys))
            _expandedDetails[target.Name] = keys = new(StringComparer.Ordinal);
        if (!keys.Add(target.Key)) keys.Remove(target.Key);
        await RefreshInteractivePreviewAsync();
    }

    /// <summary>重排本轮预览，沿用联动输入、矩阵选择和主行展开状态。</summary>
    /// <returns>刷新操作，不产生新的设计稿记录。</returns>
    internal Task<string> RefreshInteractivePreviewAsync() => RenderPreviewAsync(_currentPreviewInputs, true);

    /// <summary>离开预览、切换模板或重新授权数据时立即丢弃临时输入与交互标识。</summary>
    internal void EndInteractivePreview()
    {
        _interactivePreviewGeneration++;
        if (_currentPreviewInputs is { Count: > 0 } || _expandedDetails.Count > 0 || InMatrixDetail)
            ClearGeneratedDownloads();
        EndMatrixDetail();
        _detailCommands.Clear();
        _expandedDetails.Clear();
        _matrixPreview.Clear();
        _currentPreviewInputs = null;
        PreviewHtml = null;
    }
}

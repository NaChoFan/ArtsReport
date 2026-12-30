using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private readonly Dictionary<string, string> _matrixDetailCommands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ReportHyperlink Link, string Value, string? Region)> _chartDetailCommands = new(StringComparer.Ordinal);
    private (string Expression, string Label)? _mapTitle;
    private readonly Dictionary<string, object?> _matrixDetailParameters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReportDocument> _matrixDetailFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ReportDocument, ReportPreviewData?> _detailPreviewData = new(ReferenceEqualityComparer.Instance);
    private ReportDocument? _matrixDetailOwner;
    private ReportDocument? _matrixDetailView;

    /// <summary>当前是否正在查看交叉表的临时明细，不修改原页面可见性。</summary>
    internal bool InMatrixDetail => _matrixDetailView is not null;

    /// <summary>由普通文字或图片进入的明细返回主报表，其余交互继续显示返回交叉表。</summary>
    internal bool InComponentDetail { get; private set; }

    /// <summary>仅登记本次渲染器生成的交叉表选中值。浏览器只接收一次性随机编号。</summary>
    /// <param name="payload">矩阵身份、角色和已求值的列行键。</param>
    /// <returns>本次预览允许提交的短期标识。</returns>
    private string RegisterMatrixDetail(string payload)
    {
        string token = Guid.NewGuid().ToString("N");
        _matrixDetailCommands[token] = payload;
        return token;
    }

    /// <summary>仅在当前报表内登记已渲染饼图片段的分类值，外部模板不能反向访问主报表页面。</summary>
    /// <param name="component">当前渲染的图表布局。</param>
    /// <param name="category">分类聚合完成后的键。</param>
    /// <returns>受信任的临时命令编号，或不可用时的空值。</returns>
    private string? RegisterChartDetail(LayoutComponent component, string category)
    {
        if (component.HyperlinkKind != ReportHyperlinkKind.DetailPage || component.DetailTarget is not { Length: > 0 } target ||
            _matrixDetailView is not null && !ReferenceEquals(_matrixDetailView.Parameters, Report.Parameters)) return null;
        return RegisterDetailValue(component, target, category);
    }

    /// <summary>只登记主报表已渲染的普通文本、图片和地图地物。外部明细不能发起新的明细请求。</summary>
    private string? RegisterComponentDetail(int page, LayoutComponent component)
    {
        if (InMatrixDetail || component.Content is not (TextLayoutContent or PictureLayoutContent) && component.MapRegionLabel is null ||
            component.HyperlinkKind is not (ReportHyperlinkKind.DetailPage or ReportHyperlinkKind.DetailReport) ||
            component.DetailTarget is not { Length: > 0 } target) return null;
        return RegisterDetailValue(component, target, component.HyperlinkValue ?? "");
    }

    /// <summary>组件与图表共用一次性标识，点击时只使用布局冻结的行值和报表声明的目标。</summary>
    private string RegisterDetailValue(LayoutComponent component, string target, string value)
    {
        string token = Guid.NewGuid().ToString("N");
        _chartDetailCommands[token] = (new()
        {
            Kind = component.HyperlinkKind, DetailTarget = target, DetailParameterName = component.DetailParameterName,
        }, value, component.MapRegionLabel);
        return token;
    }

    /// <summary>只识别完整的空间键到区域名映射。只把点击时已冻结的标签用于标题，不执行遍历或脚本。</summary>
    private (string Expression, string Label)? RegionTitle(ReportHyperlink link, string? label)
    {
        if (string.IsNullOrEmpty(label) || link.Kind != ReportHyperlinkKind.DetailPage ||
            link.DetailParameterName is not { Length: > 0 } parameter || Report.ScriptCode is not { Length: > 0 and <= 16384 } source) return null;
        const string pattern = """\A(?:using[\w.]+;)*namespaceFastReport\{publicclassReportScript\{privateDictionary<string,string>(?<table>\w+)=newDictionary<string,string>\(\);""" +
            """privatevoid(?<handler>\w+)\(object\w+,EventArgs\w+\)\{foreach\(ShapeBase(?<shape>\w+)in\w+\.Shapes\)\{""" +
            """var(?<key>\w+)=\k<shape>\.SpatialData\.GetValue\("(?<column>\w+)"\);var(?<value>\w+)=\k<shape>\.SpatialData\.GetValue\("(?<label>\w+)"\);""" +
            """\k<table>\[\k<key>\]=\k<value>;\}\}\}\}\z""";
        Match match;
        try
        {
            string code = string.Concat(source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            match = Regex.Match(new string(code.Where(c => !char.IsWhiteSpace(c)).ToArray()), pattern,
                RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (RegexMatchTimeoutException) { return null; }
        if (!match.Success || !Report.Pages.SelectMany(p => p.Bands).Any(b => b.BeforePrintEvent == match.Groups["handler"].Value &&
            b.Components.OfType<MapObject>().Any(map => map.SpatialColumn == match.Groups["column"].Value &&
                map.LabelColumn == match.Groups["label"].Value && map.Hyperlink?.DetailTarget == link.DetailTarget))) return null;
        return ("[" + match.Groups["table"].Value + "[[Parameters." + parameter + "]]]", label);
    }

    /// <summary>从用户明确选择的本地模板建立会话内明细。只读取模板结构，禁止根据超链接访问路径或连接其数据源。</summary>
    /// <param name="fileName">文件选择器返回的文件名称。</param>
    /// <param name="stream">用户选择的文件流。</param>
    /// <param name="declaredTarget">组件声明的逻辑名称。用户可为同一逻辑名称明确选择另一格式的副本。</param>
    /// <returns>经过严格检查的文件在当前设计会话中登记完毕。</returns>
    internal async Task RegisterMatrixDetailFileAsync(string fileName, Stream stream, string? declaredTarget = null)
    {
        var owner = Report;
        var detail = await _templateService.LoadAsync(stream, fileName, new ReportLoadOptions { RejectUnsupportedContent = true });
        if (!ReferenceEquals(owner, Report)) return;
        if (!ReferenceEquals(_matrixDetailOwner, owner))
        {
            _matrixDetailFiles.Clear();
            _detailPreviewData.Clear();
        }
        _matrixDetailOwner = owner;
        string target = string.IsNullOrEmpty(declaredTarget) ? fileName : declaredTarget;
        if (_matrixDetailFiles.TryGetValue(target, out var previous)) _detailPreviewData.Remove(previous);
        _matrixDetailFiles[target] = detail;
        InvalidateGeneratedFiles();
    }

    /// <summary>只有本次手动选择过明细模板，才允许为它另选本地记录。</summary>
    /// <param name="target">主表中声明的逻辑目标。</param>
    /// <returns>当前会话中该目标是否已登记。</returns>
    internal bool HasDetailTemplate(string target)
        => ReferenceEquals(_matrixDetailOwner, Report) && _matrixDetailFiles.ContainsKey(target);

    /// <summary>将本地文件限定在已选择的明细模板内。预检失败不回退到主表记录，不改变主表结构。</summary>
    /// <param name="target">已登记的逻辑目标。</param>
    /// <param name="input">用户显式选择的预览记录流，限制为一 MiB。</param>
    /// <returns>完成明细数据预检和会话登记的任务。</returns>
    internal async Task RegisterDetailDataAsync(string target, Stream input)
    {
        if (!HasDetailTemplate(target)) throw new ReportDataSourceException("请先选择明细模板。");
        var detail = _matrixDetailFiles[target];
        _detailPreviewData[detail] = null;
        InvalidateGeneratedFiles();
        int version = _previewDataVersion;
        using StreamReader reader = new(input, leaveOpen: true);
        var records = ReportPreviewData.ParseLocalFile(detail, await reader.ReadToEndAsync());
        await records.ResolveAsync(detail);
        EnsurePreviewDataVersion(version);
        if (!HasDetailTemplate(target) || !ReferenceEquals(_matrixDetailFiles[target], detail))
            throw new ReportDataSourceException("明细模板已切换，请重新选择数据。");
        _detailPreviewData[detail] = records;
    }

    /// <summary>打开当前矩阵明确配置的明细页或用户已登记的附属报表，只传递目标已经声明的参数，沿用本次预览的授权数据。</summary>
    /// <param name="command">本次预览中实际呈现的单元格命令编号。</param>
    /// <returns>显示明细的任务。已失效或伪造的编号不改变当前预览。</returns>
    internal async Task OpenMatrixDetailAsync(string command)
    {
        if (IsBusy || PreviewHtml is null) return;
        if (_chartDetailCommands.TryGetValue(command, out var choice))
        {
            if (!InMatrixDetail) InComponentDetail = true;
            _mapTitle = RegionTitle(choice.Link, choice.Region);
            await ShowMatrixDetailAsync(choice.Link, [choice.Value]);
            if (!InMatrixDetail)
            {
                InComponentDetail = false;
                _mapTitle = null;
            }
            return;
        }
        if (InMatrixDetail || !_matrixDetailCommands.TryGetValue(command, out var payload)) return;
        using var content = JsonDocument.Parse(payload);
        var root = content.RootElement;
        string? id = root.GetProperty("matrixId").GetString();
        var matches = EnumerateComponents(Report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))
            .OfType<MatrixObject>().Where(item => item.Id == id).Take(2).ToArray();
        if (matches.Length != 1) return;
        var matrix = matches[0];
        var link = root.GetProperty("role").GetString() switch
        {
            "row" => matrix.RowHeaderLink, "column" => matrix.ColumnHeaderLink, "detail" => matrix.DetailCellLink, _ => null,
        };
        if (link is null) return;
        var values = root.GetProperty("values").EnumerateArray().Select(value => value.GetString() ?? "").ToArray();
        await ShowMatrixDetailAsync(link, values);
    }

    /// <summary>根据已登记的角色或图表选择更新明细参数。分类钻取仅覆盖当前分类，不丢失前一步人员或类别筛选。</summary>
    private async Task ShowMatrixDetailAsync(ReportHyperlink link, string[] values)
    {
        if (link.DetailTarget is not { Length: > 0 } target) return;
        ReportDocument? view = null;
        if (link.Kind == ReportHyperlinkKind.DetailPage &&
            Report.Pages.Count(page => string.Equals(page.Name, target, StringComparison.OrdinalIgnoreCase)) == 1)
        {
            view = Report.ResolveSubreport(new SubreportObject { ReportPageName = target });
            if (view is null) return;
            var original = view.Pages[0];
            view.Pages[0] = new ReportPage
            {
                Id = original.Id, Name = original.Name, Settings = original.Settings, Bands = original.Bands, Watermark = original.Watermark,
                OutlineExpression = original.OutlineExpression, TitleBeforeHeader = original.TitleBeforeHeader, Visible = true,
            };
            view.MaxPages = Report.MaxPages;
        }
        else if (link.Kind == ReportHyperlinkKind.DetailReport && ReferenceEquals(_matrixDetailOwner, Report))
            _matrixDetailFiles.TryGetValue(target, out view);
        if (view is null)
        {
            SetError(link.Kind == ReportHyperlinkKind.DetailReport
                ? $"请在组件属性中选择明细文件“{target}”。预览不会自动读取本地路径。"
                : $"找不到唯一的明细页面“{target}”。");
            return;
        }
        if (link.DetailParameterName is { Length: > 0 } path)
        {
            var parameter = view.FindParameter(path);
            if (parameter is null || values.Length > 1 && parameter.Parameters.Count != values.Length)
            {
                SetError($"明细参数“{path}”不存在或子参数个数不匹配。请按列、行顺序声明子参数。");
                return;
            }
            var pending = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < values.Length; index++)
            {
                var slot = values.Length == 1 ? parameter : parameter.Parameters[index];
                string name = values.Length == 1 ? path : path + "." + slot.Name;
                try
                {
                    pending[name] = ReportParameterDefaultValue.Parse(new() { DataType = slot.DataType, DefaultValue = values[index] });
                }
                catch (FormatException)
                {
                    SetError($"明细参数“{name}”的值与声明类型不匹配。");
                    return;
                }
            }
            foreach (var item in pending) _matrixDetailParameters[item.Key] = item.Value;
        }
        _matrixDetailView = view;
        _matrixDetailCommands.Clear();
        await RefreshInteractivePreviewAsync();
    }

    /// <summary>退出当前明细并重新按原输入布局，清空本次传递的参数。</summary>
    /// <returns>返回原交叉表的任务。</returns>
    internal async Task BackFromMatrixDetailAsync()
    {
        if (!InMatrixDetail || IsBusy) return;
        EndMatrixDetail();
        await RefreshInteractivePreviewAsync();
    }

    /// <summary>切换预览或撤销授权时销毁短期指令和明细状态，既有模板和参数不受影响。</summary>
    private void EndMatrixDetail()
    {
        InComponentDetail = false;
        _mapTitle = null;
        _matrixDetailCommands.Clear();
        _chartDetailCommands.Clear();
        _matrixDetailParameters.Clear();
        _matrixDetailView = null;
    }
}

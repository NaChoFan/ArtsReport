using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>隔离一次设计预览中的矩阵折叠与排序。浏览器只能提交本帧登记的随机标识，不能指定模板属性或脚本。</summary>
internal sealed class MatrixPreviewState
{
    private readonly Dictionary<string, Action> _commands = new(StringComparer.Ordinal);
    private readonly HashSet<(string Matrix, string Group)> _toggles = [];
    private readonly Dictionary<(string Matrix, bool ByRows), (string Key, bool Descending)> _sort = [];

    /// <summary>开始新的预览渲染，保留当前排序和折叠状态，使旧帧产生的命令失效。</summary>
    /// <returns>可传给本次布局的当前会话。</returns>
    internal MatrixPreviewState BeginRender()
    {
        _commands.Clear();
        return this;
    }

    /// <summary>切换报表或关闭预览时清空全部会话信息。</summary>
    internal void Clear()
    {
        _commands.Clear();
        _toggles.Clear();
        _sort.Clear();
    }

    /// <summary>查找并消费一个当前预览签发的操作。失效、伪造或已处理的标识不得改变状态。</summary>
    /// <param name="key">HTML 预览按钮传回的命令标识。</param>
    /// <returns>已成功切换模板外部的会话状态时返回真。</returns>
    internal bool Execute(string key)
    {
        if (!_commands.TryGetValue(key, out var apply)) return false;
        _commands.Clear();
        apply();
        return true;
    }

    /// <summary>读取某个组的可见状态，首次显示沿用模板中的初始值。</summary>
    /// <param name="matrix">所属矩阵。</param>
    /// <param name="group">带轴标识的稳定分组键。</param>
    /// <param name="initial">初始可见性。</param>
    /// <returns>应用临时切换后的实际可见性。</returns>
    internal bool Visible(MatrixObject matrix, string group, bool initial) => initial != _toggles.Contains((matrix.Id, group));

    /// <summary>在一个可用标题上登记展开或收起命令，打印和模板中均不包含命令本身。</summary>
    /// <param name="matrix">命令指向的矩阵。</param>
    /// <param name="group">待切换的轴及分组键。</param>
    /// <returns>仅当前渲染周期有效的操作标识。</returns>
    internal string Toggle(MatrixObject matrix, string group)
    {
        var id = (matrix.Id, group);
        string key = Guid.NewGuid().ToString("N");
        _commands[key] = () => { if (!_toggles.Add(id)) _toggles.Remove(id); };
        return key;
    }

    /// <summary>登记按指定行或列的聚合值重排另一轴的命令，同一标题再次点击时反转顺序。</summary>
    /// <param name="matrix">待排序的矩阵。</param>
    /// <param name="byRows">是否按选定列重排行。</param>
    /// <param name="member">参与排序的成员键，空字符串代表整个轴的合计。</param>
    /// <returns>本帧有效的操作标识。</returns>
    internal string Sort(MatrixObject matrix, bool byRows, string member)
    {
        var id = (matrix.Id, byRows);
        string key = Guid.NewGuid().ToString("N");
        _commands[key] = () => _sort[id] = (member, !_sort.TryGetValue(id, out var current) || current.Key != member || !current.Descending);
        return key;
    }

    /// <summary>取得当前轴的临时排序依据。没有交互操作则沿用模板配置。</summary>
    /// <param name="matrix">正在排版的矩阵。</param>
    /// <param name="byRows">选择行轴或列轴。</param>
    /// <returns>行列成员的稳定键及是否降序。</returns>
    internal (string Key, bool Descending)? SortChoice(MatrixObject matrix, bool byRows)
        => _sort.TryGetValue((matrix.Id, byRows), out var choice) ? choice : null;

    /// <summary>将当前报告内唯一同名的单格按钮绑定到指定矩阵的行名称排序。模板名称本身不能构造命令。</summary>
    /// <param name="report">当前布局文档。</param>
    /// <param name="button">可能用作排序按钮的单格表格。</param>
    /// <param name="grid">已完成文本求值的本次表格输出。</param>
    internal void AttachSortButton(ReportDocument? report, TableObject button, TableLayoutContent grid)
    {
        if (report is null || grid.Rows.Count != 1 || grid.Rows[0].Cells.Count != 1) return;
        var targets = report.Pages.SelectMany(page => page.Bands).Where(band => band.Components.Contains(button))
            .SelectMany(band => band.Components).OfType<MatrixObject>()
            .Where(matrix => matrix.Advanced is { AllowSort: true } options && options.SortButtonName == button.Name).ToArray();
        if (targets is not [var target]) return;
        var cell = grid.Rows[0].Cells[0];
        cell.PreviewTableCommand = Sort(target, true, "label");
        if (cell.Text is "↑" or "↓") cell.Text = SortChoice(target, true) is { Key: "label", Descending: true } ? "↓" : "↑";
    }
}

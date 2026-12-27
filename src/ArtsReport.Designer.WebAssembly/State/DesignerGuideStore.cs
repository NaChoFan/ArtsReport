using System.Text.Json.Serialization;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>定义设计器手工参考线的方向。</summary>
public enum DesignerGuideOrientation
{
    /// <summary>沿页面纵向延伸、用于约束组件横坐标的参考线。</summary>
    Vertical,

    /// <summary>沿页面横向延伸、用于约束组件纵坐标的参考线。</summary>
    Horizontal,
}

/// <summary>
/// 保存全部报表页面的设计器参考线。
/// 参考线只辅助模板编辑，不属于报表输出模型，因此单独保存到浏览器工作区设置。
/// </summary>
public sealed class DesignerGuideStore
{
    /// <summary>获取或设置以页面稳定标识为键的参考线集合。</summary>
    public Dictionary<string, DesignerPageGuides> Pages { get; set; } = new(StringComparer.Ordinal);

    /// <summary>获取或创建指定页面的参考线集合。</summary>
    /// <param name="pageId">报表页面稳定标识。</param>
    /// <returns>指定页面的参考线集合。</returns>
    public DesignerPageGuides GetOrCreate(string pageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        Pages ??= new Dictionary<string, DesignerPageGuides>(StringComparer.Ordinal);
        if (!Pages.TryGetValue(pageId, out DesignerPageGuides? guides))
        {
            guides = new DesignerPageGuides();
            Pages[pageId] = guides;
        }

        return guides;
    }

    /// <summary>清理反序列化后无效的页面键和参考线坐标。</summary>
    public void Normalize()
    {
        Pages ??= new Dictionary<string, DesignerPageGuides>(StringComparer.Ordinal);
        Pages = Pages
            .Where(item => !string.IsNullOrWhiteSpace(item.Key) && item.Value is not null)
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        foreach (DesignerPageGuides guides in Pages.Values) guides.Normalize();
    }
}

/// <summary>保存单个报表页面的横向和纵向参考线，以及本次会话内的参考线撤销历史。</summary>
public sealed class DesignerPageGuides
{
    private readonly Stack<DesignerGuideSnapshot> _undoHistory = [];

    /// <summary>获取或设置纵向参考线的页面横坐标，单位为毫米。</summary>
    public List<double> Vertical { get; set; } = [];

    /// <summary>获取或设置横向参考线的页面纵坐标，单位为毫米。</summary>
    public List<double> Horizontal { get; set; } = [];

    /// <summary>获取是否可以撤销最近一次参考线添加、移动或删除。</summary>
    [JsonIgnore]
    public bool CanUndo => _undoHistory.Count > 0;

    /// <summary>获取指定方向的只读坐标集合。</summary>
    /// <param name="orientation">参考线方向。</param>
    /// <returns>指定方向的毫米坐标集合。</returns>
    public IReadOnlyList<double> GetPositions(DesignerGuideOrientation orientation) => GetMutablePositions(orientation);

    /// <summary>添加一条参考线，并创建一个独立撤销步骤。</summary>
    /// <param name="orientation">参考线方向。</param>
    /// <param name="position">页面毫米坐标。</param>
    /// <returns>新参考线在方向集合中的索引；坐标无效时返回 -1。</returns>
    public int Add(DesignerGuideOrientation orientation, double position)
    {
        if (!double.IsFinite(position) || position < 0) return -1;
        CaptureUndo();
        List<double> positions = GetMutablePositions(orientation);
        positions.Add(position);
        return positions.Count - 1;
    }

    /// <summary>移动一条参考线，并把完整拖动合并为一个撤销步骤。</summary>
    /// <param name="orientation">参考线方向。</param>
    /// <param name="index">参考线索引。</param>
    /// <param name="position">新的页面毫米坐标。</param>
    /// <returns>是否实际修改了参考线。</returns>
    public bool Move(DesignerGuideOrientation orientation, int index, double position)
    {
        List<double> positions = GetMutablePositions(orientation);
        if (index < 0 || index >= positions.Count || !double.IsFinite(position) || position < 0) return false;
        if (Math.Abs(positions[index] - position) < .001) return false;
        CaptureUndo();
        positions[index] = position;
        return true;
    }

    /// <summary>删除一条参考线，并创建一个独立撤销步骤。</summary>
    /// <param name="orientation">参考线方向。</param>
    /// <param name="index">参考线索引。</param>
    /// <returns>是否删除成功。</returns>
    public bool Remove(DesignerGuideOrientation orientation, int index)
    {
        List<double> positions = GetMutablePositions(orientation);
        if (index < 0 || index >= positions.Count) return false;
        CaptureUndo();
        positions.RemoveAt(index);
        return true;
    }

    /// <summary>撤销最近一次参考线编辑。</summary>
    /// <returns>是否恢复了历史状态。</returns>
    public bool Undo()
    {
        if (!_undoHistory.TryPop(out DesignerGuideSnapshot? snapshot)) return false;
        Vertical = [.. snapshot.Vertical];
        Horizontal = [.. snapshot.Horizontal];
        return true;
    }

    /// <summary>移除非有限值、负坐标和重复坐标，并按位置排序。</summary>
    public void Normalize()
    {
        Vertical = NormalizePositions(Vertical);
        Horizontal = NormalizePositions(Horizontal);
    }

    private void CaptureUndo() => _undoHistory.Push(new DesignerGuideSnapshot([.. Vertical], [.. Horizontal]));

    private List<double> GetMutablePositions(DesignerGuideOrientation orientation) =>
        orientation == DesignerGuideOrientation.Vertical ? Vertical : Horizontal;

    private static List<double> NormalizePositions(IEnumerable<double>? positions) =>
        (positions ?? [])
            .Where(position => double.IsFinite(position) && position >= 0)
            .DistinctBy(position => Math.Round(position, 3))
            .OrderBy(position => position)
            .ToList();

    private sealed record DesignerGuideSnapshot(IReadOnlyList<double> Vertical, IReadOnlyList<double> Horizontal);
}

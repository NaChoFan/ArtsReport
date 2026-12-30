using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 提供页面和报表带结构编辑能力。
/// </summary>
public sealed partial class DesignerState
{
    /// <summary>获取当前页面是否允许删除。</summary>
    public bool CanDeleteSelectedPage => SelectedPage is not null && Report.Pages.Count > 1;

    /// <summary>获取当前页面是否可以向前移动。</summary>
    public bool CanMoveSelectedPageBackward => SelectedPage is not null && Report.Pages.IndexOf(SelectedPage) > 0;

    /// <summary>获取当前页面是否可以向后移动。</summary>
    public bool CanMoveSelectedPageForward => SelectedPage is not null && Report.Pages.IndexOf(SelectedPage) is int index && index >= 0 && index < Report.Pages.Count - 1;

    /// <summary>获取当前报表带是否可以向上移动。</summary>
    public bool CanMoveSelectedBandUp => SelectedPage is not null && SelectedBand is not null && SelectedPage.Bands.IndexOf(SelectedBand) > 0;

    /// <summary>获取当前报表带是否可以向下移动。</summary>
    public bool CanMoveSelectedBandDown => SelectedPage is not null && SelectedBand is not null && SelectedPage.Bands.IndexOf(SelectedBand) is int index && index >= 0 && index < SelectedPage.Bands.Count - 1;
    /// <summary>新增空白页面，自动生成唯一名称并切换到该页面。</summary>
    public void AddPage()
    {
        CaptureEditSnapshot();
        ReportPage page = new() { Name = CreateUniquePageName() };
        Report.Pages.Add(page);
        SelectedPage = page;
        SelectedBand = null;
        SelectedComponent = null;
        ResetComponentSelection();
        StatusMessage = $"已添加页面 {page.Name}。";
        MarkChanged();
    }

    /// <summary>删除当前页面；为保证模板始终可设计，最后一个页面不允许删除。</summary>
    /// <returns>删除成功时返回 <see langword="true"/>。</returns>
    public bool DeleteSelectedPage()
    {
        if (SelectedPage is null || Report.Pages.Count <= 1) return false;
        int index = Report.Pages.IndexOf(SelectedPage);
        if (index < 0) return false;
        CaptureEditSnapshot();
        string name = SelectedPage.Name;
        Report.Pages.RemoveAt(index);
        SelectedPage = Report.Pages[Math.Min(index, Report.Pages.Count - 1)];
        SelectedBand = null;
        SelectedComponent = null;
        ResetComponentSelection();
        StatusMessage = $"已删除页面 {name}。";
        MarkChanged();
        return true;
    }

    /// <summary>将当前页面向前或向后移动一个位置。</summary>
    /// <param name="offset">移动方向，负数向前，正数向后。</param>
    /// <returns>实际发生移动时返回 <see langword="true"/>。</returns>
    public bool MoveSelectedPage(int offset)
    {
        if (SelectedPage is null || offset == 0) return false;
        int sourceIndex = Report.Pages.IndexOf(SelectedPage);
        int targetIndex = Math.Clamp(sourceIndex + Math.Sign(offset), 0, Report.Pages.Count - 1);
        if (sourceIndex < 0 || sourceIndex == targetIndex) return false;
        CaptureEditSnapshot();
        Report.Pages.RemoveAt(sourceIndex);
        Report.Pages.Insert(targetIndex, SelectedPage);
        StatusMessage = $"已移动页面 {SelectedPage.Name}。";
        MarkChanged();
        return true;
    }

    /// <summary>向当前页面添加指定类型的报表带，并按照常用打印顺序放置。</summary>
    /// <param name="kind">报表带类型。</param>
    /// <returns>创建的报表带；未选择页面时返回 <see langword="null"/>。</returns>
    public ReportBand? AddBand(ReportBandKind kind)
        => InsertBand(kind, null, null);

    /// <summary>提供当前数据带可用的主从关系，仅显示两端都已启用且关联列匹配的定义。</summary>
    /// <param name="parent">当前页面内作为主表的数据带。</param>
    /// <returns>在属性面板可直接选择的主从关系。</returns>
    internal IEnumerable<ReportDataRelation> DetailRelations(ReportBand parent)
    {
        if (parent.Kind != ReportBandKind.Data || SelectedPage?.Bands.Contains(parent) != true ||
            GetDataBandBinding(parent).Source is not { Enabled: true } source) return [];
        return AvailableDetailRelations(Report, source);
    }

    /// <summary>手工添加明细与向导共用关系筛选。只有当前文档中的主源和匹配的启用关系可用于绑定。</summary>
    /// <param name="report">当前设计文档，不能使用旧稿中的关系对象。</param>
    /// <param name="source">拟作为主表的已注册源。</param>
    /// <returns>两端都已启用、关系名称唯一且键列数量匹配的关系。</returns>
    internal static IEnumerable<ReportDataRelation> AvailableDetailRelations(ReportDocument report, ReportDataSource source)
    {
        if (!source.Enabled || !report.DataSources.Contains(source)) yield break;
        var names = report.DataRelations.Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var group in names)
        {
            if (group.Count() != 1) continue;
            var relation = group.Single();
            if (!relation.Enabled ||
                !string.Equals(relation.ParentDataSourceName, source.Name, StringComparison.OrdinalIgnoreCase) ||
                report.FindDataSource(relation.ChildDataSourceName) is not { Enabled: true }) continue;
            var (master, detail) = ReportRelationReferences.GetKeyColumns(relation);
            if (master.Length > 0 && master.Length == detail.Length) yield return relation;
        }
    }

    /// <summary>从选中主带的已声明关系创建明细带，一步绑定父带、从数据源和关系名。</summary>
    /// <param name="relation">当前模板字典中的已启用关系。</param>
    /// <returns>新选中的明细带。切换文档或禁用关系后不执行旧命令。</returns>
    internal ReportBand? AddDetailBand(ReportDataRelation relation)
    {
        if (SelectedBand is not { } parent || !DetailRelations(parent).Contains(relation)) return null;
        return InsertBand(ReportBandKind.Data, parent, relation);
    }

    /// <summary>一般报表带按打印顺序插入，关系明细跟在主带之后。绑定和创建共用一个撤销快照。</summary>
    /// <param name="kind">报表带类型。</param>
    /// <param name="parent">创建关系明细时对应的主带。</param>
    /// <param name="relation">可选的主从关系定义。</param>
    /// <returns>新建并选中的报表带。</returns>
    private ReportBand? InsertBand(ReportBandKind kind, ReportBand? parent, ReportDataRelation? relation)
    {
        if (SelectedPage is null) return null;
        CaptureEditSnapshot();
        ReportBand band = new()
        {
            Name = CreateUniqueBandName(kind), Kind = kind, Height = GetDefaultBandHeight(kind),
            ParentBandName = parent?.Name, RelationName = relation?.Name, DataSourceName = relation?.ChildDataSourceName,
        };
        int rank = GetBandRank(kind);
        int insertIndex = parent is null ? SelectedPage.Bands.FindLastIndex(item => GetBandRank(item.Kind) <= rank) + 1
            : SelectedPage.Bands.IndexOf(parent) + 1;
        SelectedPage.Bands.Insert(insertIndex, band);
        SelectedBand = band;
        SelectedComponent = null;
        ResetComponentSelection();
        StatusMessage = $"已添加 {kind} 报表带。";
        MarkChanged();
        return band;
    }

    /// <summary>删除当前报表带及其所含组件，并选择相邻报表带或所属页面。</summary>
    /// <returns>删除成功时返回 <see langword="true"/>。</returns>
    public bool DeleteSelectedBand()
    {
        if (SelectedPage is null || SelectedBand is null) return false;
        int index = SelectedPage.Bands.IndexOf(SelectedBand);
        if (index < 0) return false;
        CaptureEditSnapshot();
        string name = SelectedBand.Name;
        SelectedPage.Bands.RemoveAt(index);
        foreach (var toggle in SelectedPage.Bands.SelectMany(band => band.Components).OfType<CheckBoxObject>()
            .Where(item => string.Equals(item.DetailBandName, name, StringComparison.OrdinalIgnoreCase)))
        {
            toggle.DetailBandName = null;
            toggle.DetailKeyField = null;
        }
        SelectedBand = SelectedPage.Bands.Count == 0 ? null : SelectedPage.Bands[Math.Min(index, SelectedPage.Bands.Count - 1)];
        SelectedComponent = null;
        ResetComponentSelection();
        StatusMessage = $"已删除报表带 {name}。";
        MarkChanged();
        return true;
    }

    /// <summary>将当前报表带向上或向下移动一个位置。</summary>
    /// <param name="offset">移动方向，负数向上，正数向下。</param>
    /// <returns>实际发生移动时返回 <see langword="true"/>。</returns>
    public bool MoveSelectedBand(int offset)
    {
        if (SelectedPage is null || SelectedBand is null || offset == 0) return false;
        int sourceIndex = SelectedPage.Bands.IndexOf(SelectedBand);
        int targetIndex = Math.Clamp(sourceIndex + Math.Sign(offset), 0, SelectedPage.Bands.Count - 1);
        if (sourceIndex < 0 || sourceIndex == targetIndex) return false;
        CaptureEditSnapshot();
        SelectedPage.Bands.RemoveAt(sourceIndex);
        SelectedPage.Bands.Insert(targetIndex, SelectedBand);
        StatusMessage = $"已移动报表带 {SelectedBand.Name}。";
        MarkChanged();
        return true;
    }

    /// <summary>修改当前报表带类型，并保留其组件和公共属性。</summary>
    /// <param name="kind">新的报表带类型。</param>
    public void ChangeSelectedBandKind(ReportBandKind kind)
    {
        if (SelectedBand is null || SelectedBand.Kind == kind) return;
        CaptureEditSnapshot();
        SelectedBand.Kind = kind;
        StatusMessage = $"已将 {SelectedBand.Name} 修改为 {kind}。";
        MarkChanged();
    }

    private string CreateUniquePageName()
    {
        HashSet<string> names = Report.Pages.Select(page => page.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int index = 1;
        while (names.Contains($"Page{index}")) index++;
        return $"Page{index}";
    }

    /// <summary>同时检查已提交页面和向导正在组装的未提交页面，避免主带与明细带重名。</summary>
    /// <param name="kind">报表带类型，用于命名前缀。</param>
    /// <param name="pendingPage">本次操作尚未写入报表的页面，没有时为空。</param>
    /// <returns>在整个模板和本次候选页面中未占用的带名。</returns>
    private string CreateUniqueBandName(ReportBandKind kind, ReportPage? pendingPage = null)
    {
        string prefix = kind.ToString();
        HashSet<string> names = Report.Pages.SelectMany(page => page.Bands).Select(band => band.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (pendingPage is not null) names.UnionWith(pendingPage.Bands.Select(band => band.Name));
        int index = 1;
        while (names.Contains($"{prefix}{index}")) index++;
        return $"{prefix}{index}";
    }

    private static double GetDefaultBandHeight(ReportBandKind kind) => kind switch
    {
        ReportBandKind.Data => 35,
        ReportBandKind.ReportTitle or ReportBandKind.ReportSummary => 24,
        _ => 18,
    };

    /// <summary>统一功能区、画布和属性面板的报表带名称。</summary>
    internal static string GetBandKindText(ReportBandKind kind, bool compact = false) => kind switch
    {
        ReportBandKind.ReportTitle => "报表标题",
        ReportBandKind.PageHeader => "页眉",
        ReportBandKind.Overlay => "页面背景",
        ReportBandKind.ColumnHeader => "列头",
        ReportBandKind.DataHeader => "数据头",
        ReportBandKind.Data => compact ? "数据" : "数据带",
        ReportBandKind.DataFooter => "数据尾",
        ReportBandKind.ColumnFooter => "列尾",
        ReportBandKind.Child => "子带",
        ReportBandKind.GroupHeader => "分组头",
        ReportBandKind.GroupFooter => "分组尾",
        ReportBandKind.PageFooter => "页脚",
        ReportBandKind.ReportSummary => "报表汇总",
        _ => kind.ToString(),
    };

    private static int GetBandRank(ReportBandKind kind) => kind switch
    {
        ReportBandKind.ReportTitle => 0,
        ReportBandKind.PageHeader => 1,
        ReportBandKind.ColumnHeader => 2,
        ReportBandKind.GroupHeader => 3,
        ReportBandKind.DataHeader => 4,
        ReportBandKind.Data => 5,
        ReportBandKind.DataFooter => 6,
        ReportBandKind.GroupFooter => 7,
        ReportBandKind.ColumnFooter => 8,
        ReportBandKind.ReportSummary => 9,
        ReportBandKind.PageFooter => 10,
        _ => 11,
    };
}

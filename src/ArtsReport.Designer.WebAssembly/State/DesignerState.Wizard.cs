using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State.Wizard;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>按向导草稿创建普通可编辑报表带、组件和汇总。提交只生成一个撤销节点。</summary>
public sealed partial class DesignerState
{
    /// <summary>允许明确选择替换没有组件、水印、关联汇总或大纲的唯一空白页。</summary>
    internal bool CanUseBlankPage => Report.Pages.Count == 1 && Report.Totals.Count == 0 &&
        Report.Pages[0].Watermark is null && string.IsNullOrEmpty(Report.Pages[0].OutlineExpression) &&
        Report.Pages[0].Bands.All(b => b.Components.Count == 0);

    /// <summary>预检源与布局后，构造完整页面并一次性提交。拒绝在生成预览时切入其它编辑事务。</summary>
    /// <param name="draft">当前窗口的向导草稿。无效草稿不改已有报表。</param>
    /// <returns>空字符串表示已完成，否则为可直接显示的修正提示。</returns>
    internal string ApplyWizard(ReportWizardModel draft)
    {
        if (IsBusy) return "报表正在处理中，请稍后重试。";
        string problem = draft.Validate(Report);
        if (problem.Length > 0) return problem;
        if (draft.ReplaceBlank && !CanUseBlankPage) return "原页面已有内容，请改为添加新页面。";
        var settings = draft.Landscape ? new PageSettings { Width = 297, Height = 210, Orientation = PageOrientation.Landscape } : new PageSettings();
        var page = new ReportPage { Name = CreateUniquePageName(), Settings = settings };
        double width = settings.Width - settings.LeftMargin - settings.RightMargin;
        var header = new ReportBand { Name = CreateUniqueBandName(ReportBandKind.PageHeader), Kind = ReportBandKind.PageHeader, Height = draft.Cards ? 13 : 22 };
        header.Components.Add(new TextObject
        {
            Name = CreateComponentName("WizardTitle"), Text = draft.Title.Trim(), AllowExpressions = false,
            Height = 12, Width = width, Bold = true, FontSize = 16, Foreground = "#17375E",
        });
        page.Bands.Add(header);
        var rows = new ReportBand
        {
            Name = CreateUniqueBandName(ReportBandKind.Data), Kind = ReportBandKind.Data, DataSourceName = draft.Source!.Name,
            Height = draft.Cards ? draft.Selected.Count * 9 + 3 : 9,
        };
        ReportBand? group = null;
        if (draft.GroupBy.Length > 0)
        {
            rows.SortExpression = DesignerExpressionCatalog.FieldReference(rows.DataSourceName, draft.GroupBy);
            rows.SortDirection = ReportSortDirection.Ascending;
            group = new ReportBand
            {
                Name = CreateUniqueBandName(ReportBandKind.GroupHeader), Kind = ReportBandKind.GroupHeader,
                GroupExpression = rows.SortExpression, Height = 10,
                Components = [new TextObject { Name = CreateComponentName("WizardGroup"), Width = width, Height = 10,
                    Expression = rows.SortExpression, Bold = true, Background = "#DBEAFE" }],
            };
            page.Bands.Add(group);
        }
        page.Bands.Add(rows);
        AddWizardFields(draft, header, rows, width);
        AddWizardDetail(draft, page, rows, width);
        var total = draft.Sum.Length == 0 ? null : AddWizardTotal(page, draft.Sum, rows, group);
        CaptureEditSnapshot();
        if (draft.Sample is { } sample)
        {
            // 只把字段写入模板。预览行由当前窗口持有，撤销和保存均不复制业务内容。
            Report.DataSources.Add(draft.Source);
            ResetPreviewData(true);
            PublishPreviewData(Report, sample);
        }
        if (draft.ReplaceBlank) Report.Pages[0] = page;
        else Report.Pages.Add(page);
        if (total is not null) Report.Totals.Add(total);
        SelectedPage = page;
        SelectedBand = rows;
        SelectedComponent = null;
        ResetComponentSelection();
        ErrorMessage = null;
        StatusMessage = $"已生成 {page.Name}，主表共 {draft.Selected.Count} 个字段。" +
            (draft.Sample is null ? "" : "按 F5 核对样本，保存时只保留字段与版式。");
        MarkChanged();
        return "";
    }

    /// <summary>表格布局按字段等分打印区域，卡片布局按字段纵向生成标签和值。标题禁止解析表达式。</summary>
    /// <param name="draft">确定列顺序及布局样式的选择。</param>
    /// <param name="header">每页重复的页眉。</param>
    /// <param name="rows">已绑定同一数据源的明细带。</param>
    /// <param name="width">扣除边距的可用宽度，单位毫米。</param>
    private void AddWizardFields(ReportWizardModel draft, ReportBand header, ReportBand rows, double width)
    {
        double column = width / draft.Selected.Count;
        for (int i = 0; i < draft.Selected.Count; i++)
        {
            string field = draft.Selected[i];
            double left = draft.Cards ? 0 : i * column;
            double top = draft.Cards ? i * 9 : 0;
            double label = draft.Cards ? width * 0.32 : column;
            (draft.Cards ? rows : header).Components.Add(new TextObject
            {
                Name = CreateComponentName($"WizardLabel{i + 1}_"), Text = draft.Caption(field), AllowExpressions = false,
                Left = left, Top = draft.Cards ? top : 13, Width = label, Height = 9,
                Background = "#265A8C", Foreground = "#FFFFFF", Bold = true, BorderLines = ReportBorderLines.All,
                BorderColor = "#C8D5E3",
            });
            rows.Components.Add(new TextObject
            {
                Name = CreateComponentName($"WizardValue{i + 1}_"), Expression = DesignerExpressionCatalog.FieldReference(rows.DataSourceName, field),
                Left = draft.Cards ? label : left, Top = top, Width = draft.Cards ? width - label : column, Height = 9,
                BorderLines = ReportBorderLines.All, BorderColor = "#C8D5E3",
            });
        }
    }

    /// <summary>汇总绑定刚创建的明细带和实际打印带，分组时按每个组尾重置。</summary>
    /// <param name="page">尚未提交的页面。</param>
    /// <param name="field">已选择的汇总字段名。</param>
    /// <param name="rows">累计值所属的明细带。</param>
    /// <param name="group">为空时使用整页报表汇总，否则创建分组小计。</param>
    /// <returns>待随页面一同提交的合计定义。</returns>
    private ReportTotal AddWizardTotal(ReportPage page, string field, ReportBand rows, ReportBand? group)
    {
        int index = 1;
        while (Report.Totals.Any(t => t.Name.Equals($"WizardSum{index}", StringComparison.OrdinalIgnoreCase))) index++;
        var kind = group is null ? ReportBandKind.ReportSummary : ReportBandKind.GroupFooter;
        var total = new ReportTotal
        {
            Name = $"WizardSum{index}", TotalType = ReportTotalKind.Sum, Expression = DesignerExpressionCatalog.FieldReference(rows.DataSourceName, field),
            EvaluatorBandName = rows.Name, PrintOnBandName = CreateUniqueBandName(kind), ResetAfterPrint = true,
        };
        page.Bands.Add(new ReportBand
        {
            Kind = kind, Name = total.PrintOnBandName, Height = 11, GroupHeaderName = group?.Name,
            Components = [new TextObject { Name = CreateComponentName("WizardAmount"), Height = 10, Width = 170,
                Text = (group is null ? "合计 " : "小计 ") + $"[Totals.{total.Name}]", Bold = true }],
        });
        return total;
    }
}

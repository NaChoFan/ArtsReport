using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State.Wizard;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>向导主从布局生成。所有对象先写入候选页面，随主表一次性提交和撤销。</summary>
public sealed partial class DesignerState
{
    /// <summary>按选定关系生成缩进的列头与明细。列头绑定子带，仅在该主行有匹配明细时输出。</summary>
    /// <param name="draft">已验证主从关系的临时选择。</param>
    /// <param name="page">正在组装、尚未加入模板的候选页面。</param>
    /// <param name="rows">当前主记录对应的数据带。</param>
    /// <param name="width">扣除页边距的纸面宽度，以毫米计。</param>
    private void AddWizardDetail(ReportWizardModel draft, ReportPage page, ReportBand rows, double width)
    {
        if (draft.DetailRelation is not { } relation) return;
        var child = Report.FindDataSource(relation.ChildDataSourceName)!;
        var fields = ReportWizardModel.DetailColumns(child, relation);
        var detail = new ReportBand
        {
            Kind = ReportBandKind.Data, Name = CreateUniqueBandName(ReportBandKind.Data, page),
            ParentBandName = rows.Name, DataSourceName = child.Name, RelationName = relation.Name, Height = 8,
        };
        var header = new ReportBand
        {
            Kind = ReportBandKind.DataHeader, Name = CreateUniqueBandName(ReportBandKind.DataHeader, page),
            ParentBandName = detail.Name, Height = 8,
        };

        const double indent = 6;
        double column = (width - indent) / fields.Length;
        for (int i = 0; i < fields.Length; i++)
        {
            double left = indent + i * column;
            header.Components.Add(new TextObject
            {
                Name = CreateComponentName($"WizardDetailLabel{i + 1}_"), Text = fields[i].Caption,
                AllowExpressions = false, Left = left, Width = column, Height = header.Height, Bold = true,
                FontSize = 9, Background = "#E5EFF9", Foreground = "#17375E",
                BorderLines = ReportBorderLines.All, BorderColor = "#C8D5E3",
            });
            detail.Components.Add(new TextObject
            {
                Name = CreateComponentName($"WizardDetailValue{i + 1}_"),
                Expression = DesignerExpressionCatalog.FieldReference(child.Name, fields[i].Name),
                Left = left, Width = column, Height = detail.Height, FontSize = 9,
                BorderLines = ReportBorderLines.All, BorderColor = "#C8D5E3",
            });
        }
        page.Bands.Add(header);
        page.Bands.Add(detail);
    }
}

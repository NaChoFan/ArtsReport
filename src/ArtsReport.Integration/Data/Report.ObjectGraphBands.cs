using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>只为图直接父子带配置生成关系，不能沿用旧自然键把相同/空业务键的多张单据混在一起。</summary>
    private static List<(ReportBand Band, string Relation)> PlanGraphBands(ReportDocument document, IEnumerable<GraphBandEdge> edges, bool allowAssignment)
    {
        List<(ReportBand, string)> changes = [];
        foreach (GraphBandEdge edge in edges)
        {
            ReportDataRelation[] relations = document.DataRelations.Where(item => string.Equals(item.ReferenceName, edge.Reference, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (relations.Length != 1) throw new ArgumentException("对象图带关系引用不唯一或缺失。");
            string actualName = relations[0].Name;
            foreach (ReportPage page in document.Pages)
            foreach (ReportBand band in page.Bands.Where(item => item.Kind == ReportBandKind.Data && !string.IsNullOrWhiteSpace(item.ParentBandName)
                         && string.Equals(item.DataSourceName, edge.Child, StringComparison.OrdinalIgnoreCase)))
            {
                var parents = page.Bands.Where(item => item.Kind == ReportBandKind.Data && string.Equals(item.Name, band.ParentBandName, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (parents.Length != 1 || !string.Equals(parents[0].DataSourceName, edge.Parent, StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrWhiteSpace(band.ParentKeyExpression) || !string.IsNullOrWhiteSpace(band.DetailKeyExpression))
                    throw new ArgumentException("对象图从带必须使用直接父带及生成身份关系，不能混用显式自然键或跳过父级。");
                bool blank = string.IsNullOrWhiteSpace(band.RelationName);
                bool owned = string.Equals(band.RelationName, actualName, StringComparison.OrdinalIgnoreCase) || string.Equals(band.RelationName, edge.Reference, StringComparison.OrdinalIgnoreCase);
                if ((!blank && !owned) || (!allowAssignment && (blank || !string.Equals(band.RelationName, actualName, StringComparison.OrdinalIgnoreCase))))
                    throw new ArgumentException("对象图从带引用了非生成关系，请重新注册或明确修正模板关联，不能回退全量明细。");
                changes.Add((band, actualName));
            }
        }
        return changes;
    }

    /// <summary>只保存不可变元数据，不与可编辑模型关系对象共享期望身份。</summary>
    private sealed record GraphBandEdge(string Parent, string Child, string Reference);
}

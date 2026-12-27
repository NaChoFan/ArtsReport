using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>替换目标文本的后续格式列表，校验与副本在快照之前完成；不改第一项/正文/Excel码。</summary>
    /// <param name="text">目标文本组件。</param>
    /// <param name="formats">完整位置列表，空列表表示清除。</param>
    public void SetTextAdditionalFormats(TextObject text, List<ReportExpressionFormat> formats)
    {
        var copy = CloneValidatedExpressionFormats(formats);
        CaptureEditSnapshot(); text.AdditionalFormats = copy; MarkChanged();
    }

    /// <summary>批量替换所选格后续格式，各格独立副本，共用一次撤销，保留第一项/正文/跨度/样式/Excel码。</summary>
    /// <param name="formats">完整位置列表，空列表表示清除。</param>
    public void SetSelectedTableCellAdditionalFormats(List<ReportExpressionFormat> formats)
    {
        var copy = CloneValidatedExpressionFormats(formats);
        UpdateSelectedTableCells(cell => cell.AdditionalFormats = copy.Select(CloneExpressionFormat).ToList());
    }

    /// <summary>替换目标文本完整显示序列（含第一项），一次快照，不改正文、样式或独立Excel码。</summary>
    /// <param name="text">目标文本组件。</param>
    /// <param name="formats">至少一项的完整序列；第一项General可用两个空策略表示。</param>
    public void SetTextFormatSequence(TextObject text, List<ReportExpressionFormat> formats)
    {
        var copy = CloneValidatedFormatSequence(formats);
        CaptureEditSnapshot();
        text.NumberFormat = copy[0].NumberFormat; text.ValueFormat = copy[0].ValueFormat;
        text.AdditionalFormats = copy.Skip(1).ToList(); MarkChanged();
    }

    /// <summary>所选格完整序列统一替换，各格第一项与后续策略均独立副本，一次批量撤销。</summary>
    /// <param name="formats">包括第一项的完整合法序列，空列表拒绝，不修改各格独立Excel码。</param>
    public void SetSelectedTableCellFormatSequence(List<ReportExpressionFormat> formats)
    {
        var copy = CloneValidatedFormatSequence(formats);
        UpdateSelectedTableCells(cell =>
        {
            cell.NumberFormat = CloneNumberFormat(copy[0].NumberFormat); cell.ValueFormat = CloneValueFormat(copy[0].ValueFormat);
            cell.AdditionalFormats = copy.Skip(1).Select(CloneExpressionFormat).ToList();
        });
    }

    /// <summary>完整序列至少保留General首项，不把清空后续列表误解释成删除首项。</summary>
    internal static List<ReportExpressionFormat> CloneValidatedFormatSequence(List<ReportExpressionFormat> formats)
    {
        if (formats is null || formats.Count == 0) throw new ArgumentException("完整格式序列至少保留第一项；General可用空策略表示。", nameof(formats));
        return CloneValidatedExpressionFormats(formats, 1);
    }

    /// <summary>编辑器/命令共用列表校验和副本入口，firstExpression明确定位完整或后续序列，非法配置不触发快照。</summary>
    internal static List<ReportExpressionFormat> CloneValidatedExpressionFormats(List<ReportExpressionFormat> formats, int firstExpression = 2)
    {
        if (formats is null) throw new ArgumentException("后续表达式格式集合不能为null。", nameof(formats));
        for (int index = 0; index < formats.Count; index++)
        {
            var item = formats[index];
            string? error = item is null ? "格式项不能为null。" : item.GetValidationError();
            if (error is not null) throw new ArgumentException($"表达式{index + firstExpression}：{error}", nameof(formats));
        }
        return formats.Select(CloneExpressionFormat).ToList();
    }
}

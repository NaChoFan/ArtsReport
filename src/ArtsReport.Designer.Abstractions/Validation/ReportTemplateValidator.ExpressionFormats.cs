using ArtsReport.Core;

namespace ArtsReport.Designer.Abstractions;

public sealed partial class ReportTemplateValidator
{
    /// <summary>文本/普通格/Matrix角色共用位置配置检查，不猜表达式返回类型；索引从第二个表达式开始定位。</summary>
    private static void ValidateAdditionalFormats(List<ReportExpressionFormat>? formats, string path, string objectId, List<ReportValidationIssue> issues)
    {
        if (formats is null)
        {
            Add(issues, ReportValidationSeverity.Error, "EXPRESSION_FORMAT_INVALID", "后续表达式格式集合不能为null。", path, objectId);
            return;
        }
        for (int index = 0; index < formats.Count; index++)
        {
            ReportExpressionFormat? format = formats[index];
            string? error = format is null ? "后续表达式格式项不能为null。" : format.GetValidationError();
            if (error is not null) Add(issues, ReportValidationSeverity.Error, "EXPRESSION_FORMAT_INVALID", error, $"{path}/表达式格式[{index + 1}]", objectId);
        }
    }
}

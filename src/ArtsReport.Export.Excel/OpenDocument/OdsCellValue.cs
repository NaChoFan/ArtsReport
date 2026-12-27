using ArtsReport.Layout;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存从准备布局直接读取的显示值与类型原值，不进行字符串猜数或公式解释。</summary>
internal sealed class OdsCellValue
{
    /// <summary>获取显示文字，保留原空白和Unicode。</summary>
    internal string Text { get; init; } = string.Empty;
    /// <summary>获取布局已经确认的数值；非有限数只输出文字。</summary>
    internal double? NumericValue { get; init; }
    /// <summary>获取本地钟表字段，不隐式转为UTC。</summary>
    internal DateTime? DateTimeValue { get; init; }
    /// <summary>获取完整时长，ODF duration保留天数与符号。</summary>
    internal TimeSpan? TimeSpanValue { get; init; }
    /// <summary>获取是否强制写成字符串，优先于任何类型原值。</summary>
    internal bool PreserveText { get; init; }
    /// <summary>获取已准备富文本片段；null采用普通显示文字。</summary>
    internal IReadOnlyList<RichTextLayoutRun>? Runs { get; init; }
}

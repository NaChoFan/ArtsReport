using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>把手输的命名色和短十六进制值转换为网页及 Skia 共用的颜色；无效输入保留原笔画。</summary>
    /// <param name="line">当前属性栏所选直线。</param>
    /// <param name="text">取色器或色值框返回的文本。</param>
    internal void UpdateLineColor(LineObject line, string? text)
    {
        if (line.IsLocked || line != SelectedComponent) return;
        string value = text?.Trim() ?? string.Empty;
        if (value.StartsWith('#') && value.Length is 4 or 5 or 7 or 9 && value.Skip(1).All(Uri.IsHexDigit))
        {
            if (value.Length <= 5) value = "#" + string.Concat(value.Skip(1).Select(ch => new string(ch, 2)));
        }
        else
        {
            // 只用 System.Drawing.Primitives 的静态命名颜色，不依赖平台画布或用户的系统配色。
            var named = System.Drawing.Color.FromName(value);
            if (!named.IsKnownColor || named.IsSystemColor)
            {
                SetError("请填写 #RRGGBB、#AARRGGBB 或有效的命名色。");
                return;
            }
            value = named.A == 255 ? $"#{named.R:x2}{named.G:x2}{named.B:x2}" : $"#{named.ToArgb():x8}";
        }
        if (line.Color == value) return;
        CaptureEditSnapshot();
        line.Color = value;
        MarkChanged();
    }

    /// <summary>提交直线的专用磅宽。非法输入不替换原值，不产生撤销记录。</summary>
    /// <param name="line">属性栏绑定的直线，迟到的旧选择事件会被忽略。</param>
    /// <param name="text">浏览器数值框使用的小数点格式。</param>
    internal void UpdateLineWidth(LineObject line, string? text)
    {
        if (line.IsLocked || line != SelectedComponent) return;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double width)
            || !double.IsFinite(width) || width < .1 || width > float.MaxValue / 100)
        {
            SetError("请输入至少 0.1 磅的有效线宽。");
            return;
        }
        if (line.StrokeWidth == width) return;
        CaptureEditSnapshot();
        line.StrokeWidth = width;
        MarkChanged();
    }

    /// <summary>为当前直线指定具名线型。双线属于两条边框，自定义节奏走数值输入。</summary>
    /// <param name="line">当前直线。</param>
    /// <param name="style">线型下拉框的选项。</param>
    internal void SetLineStyle(LineObject line, ReportBorderStyle? style)
    {
        if (style is not { } value || !Enum.IsDefined(value) || value is ReportBorderStyle.Double or ReportBorderStyle.Custom) return;
        CommitLinePattern(line, LineDashPattern.FromStyle(value));
    }

    /// <summary>完整校验后提交以线宽为单位的自定义节奏，空值恢复实线。已规范的长周期允许原样编辑。</summary>
    /// <param name="line">目标直线。</param>
    /// <param name="text">以逗号、空格或分号分隔的十进制实数。</param>
    internal void UpdateLinePattern(LineObject line, string? text)
    {
        if (line.IsLocked || line != SelectedComponent) return;
        string[] parts = (text ?? string.Empty).Split([',', ';', ' ', '，', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<double> values = [];
        foreach (string part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                || !double.IsFinite(number) || number is < .1 or > 100)
            {
                SetError("虚线节奏的每段长度须在 0.1 至 100 倍线宽之间。");
                return;
            }
            values.Add(number);
        }
        var pattern = LineDashPattern.Normalize(values);
        if (pattern.Count < values.Count)
        {
            SetError("自定义节奏最多输入 32 段。");
            return;
        }
        CommitLinePattern(line, pattern);
    }

    /// <summary>统一保存标准或自定义节奏，分离模板集合，并仅在实际改变时记录一次撤销。</summary>
    /// <param name="line">当前直线。</param>
    /// <param name="pattern">已规范的偶数节奏。</param>
    private void CommitLinePattern(LineObject line, IReadOnlyList<double> pattern)
    {
        if (line.IsLocked || line != SelectedComponent || line.DashPattern.SequenceEqual(pattern)) return;
        CaptureEditSnapshot();
        line.DashPattern = pattern.ToList();
        MarkChanged();
    }
}

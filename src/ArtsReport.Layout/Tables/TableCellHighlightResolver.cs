using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>统一应用普通表格及Matrix角色单元格条件，调用方负责定位及恢复运行上下文。</summary>
internal static class TableCellHighlightResolver
{
    /// <summary>按声明顺序叠加，必须返回bool；取消不接受刚返回的匹配值，未实现隐藏明确失败。</summary>
    public static void Apply(TableLayoutCell cell, IEnumerable<ReportConditionalFormat> conditions, ReportLayoutOptions options,
        Action<int, Exception>? expressionFailure = null)
    {
        int ordinal = -1;
        foreach (var condition in conditions)
        {
            ordinal++;
            if (condition.GetValidationError(false) is string error) throw new ReportLayoutException(error);
            if (string.IsNullOrWhiteSpace(condition.Condition)) continue;
            options.RuntimeCancellationToken.ThrowIfCancellationRequested();
            if (options.EvaluateExpression is null) throw new ReportLayoutException("单元格条件样式需要表达式求值器。");
            bool matches;
            try
            {
                object? value = options.EvaluateExpression(condition.Condition, options.ExecutionContext);
                options.RuntimeCancellationToken.ThrowIfCancellationRequested();
                if (value is not bool result) throw new ReportLayoutException("单元格条件样式必须返回布尔值。");
                matches = result;
            }
            catch (Exception failure) when (expressionFailure is not null && ReportComponentLayoutFactory.CanObserveFailure(failure))
            {
                // 原求值与bool结果校验共用来源；空规则仍占物理序号，取消/致命异常不通知。
                expressionFailure(ordinal, failure);
                throw;
            }
            if (!matches) continue;
            if (condition.Visible == false) throw new ReportLayoutException("条件隐藏单元格尚未支持，不能静默当作可见。");
            cell.Foreground = condition.Foreground ?? cell.Foreground; cell.Background = condition.Background ?? cell.Background;
            cell.FontFamily = condition.FontFamily ?? cell.FontFamily; cell.FontSize = condition.FontSize ?? cell.FontSize;
            cell.Bold = condition.Bold ?? cell.Bold; cell.Italic = condition.Italic ?? cell.Italic;
            cell.BorderLines = condition.BorderLines ?? cell.BorderLines; cell.BorderColor = condition.BorderColor ?? cell.BorderColor;
            cell.BorderWidth = condition.BorderWidth ?? cell.BorderWidth;
            // 原生统一Border.Color/Width条件是对所有单边赋值，不能让原先显式单边覆盖吞掉后声明的条件。
            if (cell.BorderSides is { } sides)
                foreach (var side in new[] { sides.Left, sides.Top, sides.Right, sides.Bottom })
                {
                    if (side is null) continue;
                    if (condition.BorderColor is not null) side.Color = null;
                    if (condition.BorderWidth is not null) side.Width = null;
                }
        }
    }
}

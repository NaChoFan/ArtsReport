using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Scripting;

/// <summary>基础表达式和已授权的 C# 会话共用 FastReport 数字函数的显示语义。</summary>
internal static class ReportNumberFunction
{
    /// <summary>沿用报表数字格式的精度限制与 .NET 区域化 N 格式，不转换原始值的类型。</summary>
    /// <param name="value">已求值的表达式，字符串保持原文，null 和 DBNull 均显示为空串。</param>
    /// <param name="decimalDigits">显式小数位数，省略时使用当前区域的默认位数。</param>
    /// <returns>保留原数值精度、分组及负数模式的显示文本。</returns>
    /// <exception cref="ReportExpressionException">小数位数不符合报表数字格式约束。</exception>
    internal static string Format(object? value, int? decimalDigits)
    {
        NumberFormatInfo info = NumberFormatInfo.CurrentInfo;
        if (decimalDigits is int digits)
        {
            if (new ReportNumberFormat { DecimalDigits = digits }.GetValidationError() is string error)
                throw new ReportExpressionException($"FormatNumber 的{error}");
            info = (NumberFormatInfo)info.Clone();
            info.NumberDecimalDigits = digits;
        }

        return string.Format(info, "{0:N}", value);
    }
}

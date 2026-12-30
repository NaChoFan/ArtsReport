using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace Demo.Examples.Scripting;

/// <summary>
/// 示例：捕获 <see cref="ReportExpressionException"/> 并读取 <c>report.LastPreparationDiagnostic</c> 精确定位出错组件。
/// 适用场景：模板校验工具、后台运维日志精准报告“哪个页面、哪个带、哪个组件、哪条表达式”出错。
/// </summary>
public static class ExpressionDiagnosis
{
    /// <summary>
    /// 故意向文本框写入语法错误的表达式，捕获准备异常后输出组件名称与模板内定位路径。
    /// </summary>
    /// <param name="invalidExpression">待诊断的非法表达式文本（例如 <c>1 + * 2</c>）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含错误消息、组件名称及结构路径的纯文本 UTF-8 字节数组。</returns>
    public static async Task<byte[]> LocateInvalidExpressionAsync(
        string invalidExpression = "1 + * 2",
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：构造一个含故意语法错误表达式的最小报表模型。
        using Report report = new();
        report.Clear();

        var brokenAmount = new TextObject
        {
            Name = "Amount",
            Width = 100,
            Height = 10,
            Expression = invalidExpression
        };

        report.Document.Pages.Add(new ReportPage
        {
            Name = "Page1",
            Bands =
            [
                new ReportBand
                {
                    Name = "TitleBand",
                    Kind = ReportBandKind.ReportTitle,
                    Height = 12,
                    Components = [brokenAmount]
                }
            ]
        });

        // 第 2 步：执行 PrepareAsync 触发求值错误，读取 LastPreparationDiagnostic 定位信息（不包含敏感业务行数据）。
        try
        {
            await report.PrepareAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ReportExpressionException) when (report.LastPreparationDiagnostic is { } diagnostic)
        {
            string reportText =
                $"诊断说明：{diagnostic.Message}\n" +
                $"出错组件：{diagnostic.ComponentName}\n" +
                $"模板路径：{diagnostic.Path}";

            return Encoding.UTF8.GetBytes(reportText);
        }

        throw new InvalidOperationException($"表达式“{invalidExpression}”未触发预期的表达式诊断错误。");
    }
}

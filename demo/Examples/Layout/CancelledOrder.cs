using System.IO;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Layout;

/// <summary>
/// 示例：在数据读取阶段检测到非法记录时调用 <c>report.Abort()</c> 主动中止排版，修正数据后安全重排。
/// 适用场景：防止负数数量、缺失必填字段的脏数据输出成“半张错单”。
/// </summary>
public static class CancelledOrder
{
    /// <summary>
    /// 先传入负数量触发主动中止，仅当 <c>report.Aborted</c> 为真且非外部取消时替换合法数据并重新生成 HTML。
    /// </summary>
    /// <param name="cancellationToken">取消令牌；外部取消会直接向上抛出，不进入业务修正重试分支。</param>
    /// <returns>修正数据后重新渲染生成的 HTML 字节数组。</returns>
    public static async Task<byte[]> AbortInvalidOrderAsync(CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板并绑定一组包含非法负数数量的数据投影。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.RegisterData("Items", new[] { -1 }, quantity =>
        {
            // 业务校验失败时立即调用 Abort()，停止后续排版，不产出半成品页面。
            if (quantity < 0)
            {
                report.Abort();
            }

            return new Dictionary<string, object?> { ["Quantity"] = quantity };
        });

        try
        {
            await report.PrepareAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (report.Aborted && !cancellationToken.IsCancellationRequested)
        {
            // 第 2 步：确认是本例主动中止而非窗口关闭或超时取消，替换为修正后的合法数据重新渲染。
            report.RegisterJsonData("Items", """[{"Name":"修正后的商品","Quantity":1,"Price":10,"Amount":10}]""");
            report.SetParameter("Caption", "异常数量已拦截并修正");

            RenderResult recoveredResult = await report
                .RenderAsync(RenderFormat.Html, cancellationToken)
                .ConfigureAwait(false);

            return recoveredResult.Content;
        }

        throw new InvalidOperationException("非法负数数量未能按预期触发中止。");
    }
}

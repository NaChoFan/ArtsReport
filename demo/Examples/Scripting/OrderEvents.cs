using System.Globalization;
using System.IO;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Scripting;

/// <summary>
/// 示例：启用受控 C# 脚本执行并在 <c>StartReport</c> 事件与组件表达式中调用自定义脚本方法。
/// 安全提醒：仅对开发者可信的模板开启 <c>AllowScriptExecution = true</c>，切勿对外部上传模板直接开启。
/// </summary>
public static class OrderEvents
{
    /// <summary>
    /// 向模板注入折扣计算 C# 函数，在 <c>StartReport</c> 事件中试算示例并把组件表达式绑定到该函数。
    /// </summary>
    /// <param name="discountRate">折扣系数（例如 <c>0.8</c> 表示八折，范围 0.1～1.0）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含脚本计算折后金额的 HTML 字节数组。</returns>
    public static async Task<byte[]> CalculateDiscountAsync(
        decimal discountRate = 0.8m,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：加载模板并绑定商品数据。
        using Report report = new();
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        await report.LoadAsync(templatePath, cancellationToken).ConfigureAwait(false);

        report.RegisterJsonData("Items", """[{"Name":"笔记本","Quantity":2,"Price":15,"Amount":30}]""");

        // 第 2 步：写入可信的 C# 折扣函数并显式开启脚本执行开关。
        string rateLiteral = discountRate.ToString(CultureInfo.InvariantCulture);
        report.Document.ScriptCode = $"decimal Discount(decimal total) {{ return total * {rateLiteral}m; }}";
        report.AllowScriptExecution = true;

        // 第 3 步：订阅 StartReport 事件，在报表准备启动时通过 InvokeMethod 调用脚本函数更新标题。
        report.StartReport += (_, _) =>
        {
            object? samplePayable = report.InvokeMethod("Discount", [100m]);
            report.SetParameterValue("Caption", $"折后金额示例（原价 100 元，实付 {samplePayable} 元）");
        };

        // 第 4 步：将明细金额组件的表达式改为调用脚本函数 Discount(...)，并渲染 HTML。
        var amountText = (TextObject)report.FindObject("Amount")!;
        amountText.Expression = "Discount([Fields.Quantity] * [Fields.Price])";

        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

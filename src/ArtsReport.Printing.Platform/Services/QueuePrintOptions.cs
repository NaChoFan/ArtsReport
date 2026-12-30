using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>在访问队列前统一检查可落实的打印选项，防止按驱动默认值误打。</summary>
internal static class QueuePrintOptions
{
    /// <summary>仅覆盖设备和份数，其他设置沿用队列配置。错误只列出字段，不包含业务数据。</summary>
    /// <param name="options">本次作业请求的设置。</param>
    /// <exception cref="PrintException">份数超出允许范围或驱动设置无法落实。</exception>
    internal static void Validate(PrintOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> unsupported = [];
        if (options.Copies is < 1 or > 99) unsupported.Add("Copies（允许 1 至 99 份）");
        if (!string.IsNullOrWhiteSpace(options.PageRange)) unsupported.Add(nameof(PrintOptions.PageRange));
        if (options.Duplex) unsupported.Add(nameof(PrintOptions.Duplex));
        if (!string.IsNullOrWhiteSpace(options.PaperName)) unsupported.Add(nameof(PrintOptions.PaperName));
        if (options.Orientation != PrintOrientation.Auto) unsupported.Add(nameof(PrintOptions.Orientation));
        if (unsupported.Count != 0)
            throw new PrintException($"当前队列打印不支持以下设置：{string.Join("、", unsupported)}。未启动打印。");
    }
}

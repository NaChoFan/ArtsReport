using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>只针对明确授权的 ZPL 文件按物理页收集已准备的标签，不访问打印机。</summary>
internal static class ZplRfidWriter
{
    /// <summary>每张纸至多一个编码对象。复印相同对象、整页重复和分页不会修改准备快照。</summary>
    /// <param name="context">包含进程内导出选项的渲染请求。</param>
    /// <param name="format">导出器实际选择的文件类型。</param>
    /// <param name="pages">已按本次用途过滤的页面。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>每页一个编码对象或空位。未授权时完全不收集。</returns>
    internal static RfidLayoutContent?[]? Collect(RenderContext context, RenderFormat format,
        IReadOnlyList<ReportLayoutPage> pages, CancellationToken token)
    {
        if (format != RenderFormat.Zpl || context.FormatOptions is not ZplExportOptions { EnableRfidEncoding: true }) return null;
        if (context.Purpose == RenderPurpose.Preview) throw new ReportRenderingException("预览用途不允许生成 RFID 编码指令。");
        if (pages.Count == 0) return null;
        var labels = new RfidLayoutContent?[pages.Count];
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var band in pages[i].Bands)
                foreach (var component in band.Components) Visit(component, i);
        }
        return labels;

        void Visit(LayoutComponent item, int index)
        {
            token.ThrowIfCancellationRequested();
            if (item.Content is RfidLayoutContent label)
            {
                if (labels[index] != null)
                    throw new ReportRenderingException($"第 {index + 1} 页存在多个 RFID 标签，请将每个标签放在独立物理页上。");
                labels[index] = label;
            }
            foreach (var child in item.GetChildren()) Visit(child, index);
        }
    }

    /// <summary>仅使用固定的 Gen 2 写入操作、十六进制数据和已校验整数。原始模板文字不参与命令拼接。</summary>
    /// <param name="writer">当前标签文件的 ASCII 写入器。</param>
    /// <param name="label">本页唯一授权的编码对象。</param>
    internal static void Write(TextWriter writer, RfidLayoutContent? label)
    {
        if (label is null) return;
        if (label.EpcHex is { } epc)
            writer.WriteLine(FormattableString.Invariant($"^RFW,H,2,{epc.Length / 2},{(label.UseAdjustForEPC ? "A" : "E")}^FD{epc}^FS"));
        if (label.UserHex is { } user)
            writer.WriteLine(FormattableString.Invariant($"^RFW,H,{label.UserOffset},{user.Length / 2},3^FD{user}^FS"));
    }
}

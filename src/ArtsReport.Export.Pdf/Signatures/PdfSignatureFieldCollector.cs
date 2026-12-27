using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Pdf;

/// <summary>把已可见且获准导出的空白签名对象投影为按物理页定位的 AcroForm 字段。</summary>
internal static class PdfSignatureFieldCollector
{
    /// <summary>按实际绘制顺序收集，保持宿主字段顺序，模板多次输出产生的同名项依次加后缀。</summary>
    /// <param name="layout">已按导出用途过滤、暂时保留签名对象的准备结果。</param>
    /// <param name="options">可共享的宿主选项，不能原地改写。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>发现签名对象时返回附加字段的副本，否则直接返回原选项。</returns>
    internal static PdfExportOptions Collect(ReportLayoutDocument layout, PdfExportOptions options, CancellationToken token)
    {
        List<PdfFormField>? fields = null;
        HashSet<string> used = new(StringComparer.Ordinal);
        Dictionary<string, int> counters = new(StringComparer.Ordinal);
        for (int page = 0; page < layout.Pages.Count; page++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var band in layout.Pages[page].Bands)
                foreach (var component in band.Components) Visit(component, page + 1, 0, 0);
        }
        return fields == null ? options : options.WithFormFields(fields);

        void Visit(LayoutComponent component, int page, double left, double top)
        {
            token.ThrowIfCancellationRequested();
            var bounds = component.Bounds;
            left += bounds.Left;
            top += bounds.Top;
            if (component.ComponentKind == nameof(DigitalSignatureObject) && component.Content is null)
            {
                if (fields is null)
                {
                    fields = [.. options.FormFields];
                    foreach (var field in fields)
                        if (field?.Name != null) used.Add(field.Name);
                }
                if (fields.Count >= PdfFormWriter.FieldLimit) throw new ReportRenderingException("PDF 文稿最多支持 4096 个表单域。");
                fields.Add(new PdfFormField
                {
                    Kind = PdfFormFieldKind.Signature,
                    Name = UniqueName(component.SourceName, used, counters),
                    PageNumber = page,
                    Bounds = bounds with { Left = left, Top = top },
                });
            }
            foreach (var child in component.GetChildren()) Visit(child, page, left, top);
        }
    }

    /// <summary>将组件名称映射为单层字段名，避免与宿主字段、重复报表带和已带数字后缀的名称冲突。</summary>
    /// <param name="source">模板组件名称。</param>
    /// <param name="used">当前文档已使用的区分大小写字段名。</param>
    /// <param name="counters">相同基础名下一次需要检查的序号。</param>
    /// <returns>不包含层次分隔符和控制字符的唯一名称。</returns>
    private static string UniqueName(string? source, HashSet<string> used, Dictionary<string, int> counters)
    {
        string name = string.IsNullOrWhiteSpace(source) ? "Signature" : source.Trim();
        if (name.Length > 246) name = name[..(char.IsHighSurrogate(name[245]) ? 245 : 246)];
        name = new string(name.Select(c => c == '.' || char.IsControl(c) ? '_' : c).ToArray());
        if (used.Add(name)) return name;
        int number = counters.GetValueOrDefault(name, 2);
        string candidate;
        do { candidate = FormattableString.Invariant($"{name}_{number++}"); } while (!used.Add(candidate));
        counters[name] = number;
        return candidate;
    }
}

using System.Globalization;
using System.Text;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Export.Pdf;

/// <summary>写入单层 AcroForm 字段、可打印的控件注释及独立的预填外观。</summary>
internal sealed class PdfFormWriter(Dictionary<int, byte[]> objects)
{
    private const double PointsPerMillimeter = 72 / 25.4;
    /// <summary>宿主字段与模板签名域共享的单文档数量上限。</summary>
    internal const int FieldLimit = 4096;
    private int _nextId = checked(objects.Keys.Max() + 1);
    private int _fontId;
    private long _appearancePixels;

    /// <summary>在绘制前检查字段、页面范围和不兼容的输出选项。</summary>
    /// <param name="options">本次 PDF 文档选项。</param>
    /// <param name="pages">物理页列表。</param>
    internal static void ValidateOptions(PdfExportOptions options, IReadOnlyList<ReportLayoutPage> pages)
    {
        if (options.FormFields.Count == 0) return;
        if (options.Signature is not null || options.PdfA || !string.IsNullOrEmpty(options.UserPassword) || !string.IsNullOrEmpty(options.OwnerPassword))
            throw new ReportRenderingException("PDF 可填写表单暂不支持与数字签名、PDF/A 或密码加密同时启用。");
        if (options.FormFields.Count > FieldLimit) throw new ReportRenderingException("PDF 文稿最多支持 4096 个表单域。");
        HashSet<string> names = new(StringComparer.Ordinal);
        int characters = 0;
        foreach (var field in options.FormFields)
        {
            if (field is null || string.IsNullOrWhiteSpace(field.Name) || field.Name.Length > 255
                || field.Name.Contains('.') || field.Name.Any(char.IsControl) || !names.Add(field.Name))
                throw new ReportRenderingException("PDF 表单域名必须唯一且非空，不得超过 255 个字符或包含句点、控制字符。");
            if (field.PageNumber < 1 || field.PageNumber > pages.Count || !Enum.IsDefined(field.Kind))
                throw new ReportRenderingException("PDF 表单域页码越界或字段类型无效。");
            if (field.Kind == PdfFormFieldKind.Signature && (!string.IsNullOrEmpty(field.Value) || field.Checked))
                throw new ReportRenderingException("空白签名域不能包含预填值或勾选状态。");
            var page = pages[field.PageNumber - 1];
            var b = field.Bounds;
            if (!double.IsFinite(b.Left) || !double.IsFinite(b.Top) || !double.IsFinite(b.Right) || !double.IsFinite(b.Bottom)
                || b.Width < 1 || b.Height < 1 || b.Left < 0 || b.Top < 0 || b.Right > page.Width || b.Bottom > page.Height)
                throw new ReportRenderingException("PDF 表单域必须完全位于物理页中，宽高至少为 1 毫米。");
            if (field.Value is null || field.Value.Length > 4096 || field.Value.Any(char.IsControl)
                || (characters += field.Value.Length) > 1_000_000 || !double.IsFinite(field.FontSize) || field.FontSize is < 1 or > 144)
                throw new ReportRenderingException("PDF 表单文本须为单行，单域限制 4096 字符，全稿限制 100 万字符，字号须为 1 至 144 磅。");
        }
    }

    /// <summary>为每个字段生成一个合并的字段及控件字典，按页批量附加引用，保留超链接和原有目录。</summary>
    /// <param name="fields">通过校验的字段定义。</param>
    /// <param name="rootId">文档目录对象编号。</param>
    /// <param name="pageIds">PDF 页面对象编号。</param>
    /// <param name="pages">页面尺寸和页序。</param>
    /// <param name="token">调用方取消令牌。</param>
    internal void Write(IReadOnlyList<PdfFormField> fields, int rootId, IReadOnlyList<int> pageIds,
        IReadOnlyList<ReportLayoutPage> pages, CancellationToken token)
    {
        string catalog = Encoding.Latin1.GetString(objects[rootId]);
        if (catalog.Contains("/AcroForm", StringComparison.Ordinal))
            throw new ReportRenderingException("只支持向新导出的无表单 PDF 中添加字段。");
        _fontId = Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        List<string> references = [];
        Dictionary<int, List<string>> byPage = [];
        foreach (var field in fields)
        {
            token.ThrowIfCancellationRequested();
            int index = field.PageNumber - 1;
            int pageId = pageIds[index];
            var b = field.Bounds;
            double left = b.Left * PointsPerMillimeter, bottom = (pages[index].Height - b.Bottom) * PointsPerMillimeter;
            double width = b.Width * PointsPerMillimeter, height = b.Height * PointsPerMillimeter;
            string rectangle = $"{N(left)} {N(bottom)} {N(left + width)} {N(bottom + height)}";
            string content = field.Kind switch
            {
                PdfFormFieldKind.CheckBox => CheckBox(field.Checked, width, height),
                PdfFormFieldKind.Signature => $"/FT /Sig /AP << /N {Appearance(width, height, string.Empty, string.Empty)} 0 R >>",
                _ => Text(field, width, height),
            };
            int id = Add($"<< /Type /Annot /Subtype /Widget /P {pageId} 0 R /Rect [{rectangle}] /F 4 /Ff 0 " +
                $"/T {PdfPostProcessor.EncodePdfUtf16BeHex(field.Name)} /MK << /BC [0] /BG [1] >> /BS << /W 1 /S /S >> {content} >>");
            string reference = $"{id} 0 R";
            references.Add(reference);
            if (!byPage.TryGetValue(pageId, out var list)) byPage[pageId] = list = [];
            list.Add(reference);
        }
        foreach (var pair in byPage)
            PdfWidgetWriter.AttachWidgets(objects, pair.Key, string.Join(' ', pair.Value));
        string flags = fields.Any(f => f.Kind == PdfFormFieldKind.Signature) ? "/SigFlags 1 " : "";
        int formId = Add($"<< /Fields [{string.Join(' ', references)}] {flags}/NeedAppearances false " +
            $"/DR << /Font << /Helv {_fontId} 0 R >> >> /DA (/Helv 10 Tf 0 g) >>");
        objects[rootId] = PdfWidgetWriter.AppendDictionaryEntry(catalog, $"/AcroForm {formId} 0 R");
        token.ThrowIfCancellationRequested();
    }

    /// <summary>复选框的两个状态均具有完整的外观流，V、DV 和 AS 使用相同的状态名。</summary>
    /// <param name="selected">预选状态。</param>
    /// <param name="width">区域宽度，磅。</param>
    /// <param name="height">区域高度，磅。</param>
    /// <returns>控件字典中的复选框专用条目。</returns>
    private string CheckBox(bool selected, double width, double height)
    {
        int off = Appearance(width, height, string.Empty, string.Empty);
        string tick = $"0 G {N(Math.Min(width, height) * 0.12)} w 1 J 1 j {N(width * 0.2)} {N(height * 0.5)} m " +
            $"{N(width * 0.42)} {N(height * 0.25)} l {N(width * 0.8)} {N(height * 0.76)} l S";
        int on = Appearance(width, height, tick, string.Empty);
        string state = selected ? "/Yes" : "/Off";
        return $"/FT /Btn /V {state} /DV {state} /AS {state} /AP << /N << /Off {off} 0 R /Yes {on} 0 R >> >>";
    }

    /// <summary>文本值和默认值采用 Unicode 十六进制字符串。ASCII 预览使用标准字体，其他文字使用字体回退后的静态外观。</summary>
    /// <param name="field">字段定义。</param>
    /// <param name="width">区域宽度，磅。</param>
    /// <param name="height">区域高度，磅。</param>
    /// <returns>控件字典中的文本框专用条目。</returns>
    private string Text(PdfFormField field, double width, double height)
    {
        string value = PdfPostProcessor.EncodePdfUtf16BeHex(field.Value);
        string da = $"/Helv {N(field.FontSize)} Tf 0 g";
        string resources, drawing;
        if (field.Value.All(char.IsAscii))
        {
            string hex = Convert.ToHexString(Encoding.ASCII.GetBytes(field.Value));
            double baseline = Math.Max(1, (height - field.FontSize * 0.72) / 2);
            drawing = $"BT {da} 2 {N(baseline)} Td <{hex}> Tj ET";
            resources = $"/Font << /Helv {_fontId} 0 R >>";
        }
        else
        {
            int image = UnicodePreview(field, width, height);
            resources = $"/XObject << /Initial {image} 0 R >>";
            drawing = $"{N(width)} 0 0 {N(height)} 0 0 cm /Initial Do";
        }
        int appearance = Appearance(width, height, $"/Tx BMC q {drawing} Q EMC", resources);
        return $"/FT /Tx /V {value} /DV {value} /DA ({da}) /Q 0 /AP << /N {appearance} 0 R >>";
    }

    /// <summary>为标准西文字体无法覆盖的预填文字生成有界图片，编辑时阅读器仍从原始 Unicode 字段值工作。</summary>
    /// <param name="field">文字和字号。</param>
    /// <param name="width">区域宽度，磅。</param>
    /// <param name="height">区域高度，磅。</param>
    /// <returns>图片对象编号。</returns>
    private int UnicodePreview(PdfFormField field, double width, double height)
    {
        double scale = Math.Min(3, Math.Min(4096 / width, 1024 / height));
        int w = Math.Max(1, (int)Math.Ceiling(width * scale)), h = Math.Max(1, (int)Math.Ceiling(height * scale));
        if ((_appearancePixels += (long)w * h) > 64_000_000)
            throw new ReportRenderingException("PDF 表单 Unicode 预览超出 6400 万像素限制。");
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        using var line = SkiaShapedTextLine.Create(field.Value, new(), (float)(field.FontSize * scale), SKColors.Black);
        line.Draw(surface.Canvas, (float)(2 * scale), (h - line.Ascent - line.Descent) / 2);
        using var picture = surface.Snapshot();
        using var data = picture.Encode(SKEncodedImageFormat.Jpeg, 96);
        return AddStream($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", data.ToArray());
    }

    /// <summary>生成以控件左下角为原点、带白底和黑色边框的 Form XObject。</summary>
    /// <param name="width">区域宽度，磅。</param>
    /// <param name="height">区域高度，磅。</param>
    /// <param name="drawing">只含受控操作符和编码数据的绘制命令。</param>
    /// <param name="resources">本外观需要的字体或图片引用。</param>
    /// <returns>外观流对象编号。</returns>
    private int Appearance(double width, double height, string drawing, string resources)
    {
        string box = $"0 0 {N(width)} {N(height)}";
        string operations = $"q 1 g {box} re f q {drawing} Q 0 G 1 w 0.5 0.5 {N(width - 1)} {N(height - 1)} re S Q";
        return AddStream($"/Type /XObject /Subtype /Form /BBox [{box}] /Resources << {resources} >>", Encoding.ASCII.GetBytes(operations));
    }

    /// <summary>分配普通 PDF 对象。</summary>
    /// <param name="value">仅含 ASCII 的字典。</param>
    /// <returns>对象编号。</returns>
    private int Add(string value)
    {
        int id = _nextId++;
        objects.Add(id, Encoding.ASCII.GetBytes(value));
        return id;
    }

    /// <summary>按实际二进制数据长度写入流，流末换行不计入长度。</summary>
    /// <param name="entries">流字典专用条目。</param>
    /// <param name="bytes">原始或已编码的数据。</param>
    /// <returns>对象编号。</returns>
    private int AddStream(string entries, byte[] bytes)
    {
        int id = _nextId++;
        byte[] header = Encoding.ASCII.GetBytes($"<< {entries} /Length {bytes.Length} >>\nstream\n");
        objects.Add(id, [.. header, .. bytes, .. "\nendstream"u8]);
        return id;
    }

    /// <summary>将 PDF 坐标和字号写成区域无关的十进制数。</summary>
    /// <param name="value">有限值。</param>
    /// <returns>以小数点分隔的数值。</returns>
    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

using System.Text;

namespace ArtsReport.Layout;

public static partial class RichTextPlainTextConverter
{
    /// <summary>确定性Windows字体字符集映射，不读取机器当前ANSI/OEM设置；未指定/未知值继承文档代码页。</summary>
    private static int? CharsetCodePage(int charset) => charset switch
    {
        0 or 2 => 1252, 77 => 10000, 78 or 128 => 932, 129 => 949, 130 => 1361,
        134 => 936, 136 => 950, 161 => 1253, 162 => 1254, 163 => 1258,
        177 or 181 => 1255, 178 or 179 or 180 => 1256, 186 => 1257,
        204 => 1251, 222 => 874, 238 => 1250, 254 => 437, 255 => 850, _ => null,
    };

    /// <summary>直接向提供器取编码，不全局RegisterProvider；严格解码，残缺字节或未知代码页不静默输出乱码。</summary>
    private static string DecodeRtfBytes(List<byte> bytes, int codePage, Dictionary<int, Encoding> encodings)
    {
        try
        {
            if (!encodings.TryGetValue(codePage, out Encoding? encoding))
            {
                if (codePage <= 0) throw new ArgumentException("代码页必须大于零。", nameof(codePage));
                encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                    ?? Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                encodings.Add(codePage, encoding);
            }
            return encoding.GetString(bytes.ToArray());
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        { throw new ReportLayoutException($"RTF代码页{codePage}无法解码正文，请检查编码声明及完整字节序列。", exception); }
    }

}

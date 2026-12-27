using System.Text;
using System.Xml;

namespace ArtsReport.Serialization;

/// <summary>
/// 提供模板格式识别能力。
/// </summary>
public static class TemplateFormatDetector
{
    /// <summary>
    /// 根据文件名识别模板格式。无法识别时返回 <see cref="TemplateFormat.Auto"/>。
    /// </summary>
    /// <param name="fileName">模板文件名。</param>
    /// <returns>识别到的模板格式。</returns>
    public static TemplateFormat DetectByFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return TemplateFormat.Auto;
        }

        string extension = Path.GetExtension(fileName);

        return extension.ToLowerInvariant() switch
        {
            ".json" => TemplateFormat.Json,
            ".xml" => TemplateFormat.Xml,
            ".frx" => TemplateFormat.Frx,
            _ => TemplateFormat.Auto,
        };
    }

    /// <summary>
    /// 根据模板流开头字符识别模板格式。无法识别时返回 <see cref="TemplateFormat.Auto"/>。
    /// </summary>
    /// <param name="stream">模板内容流。</param>
    /// <returns>识别到的模板格式。</returns>
    public static TemplateFormat DetectByContent(Stream stream)
    {
        if (!stream.CanSeek)
        {
            return TemplateFormat.Auto;
        }

        long position = stream.Position;

        try
        {
            using StreamReader text = new(stream, Encoding.UTF8, true, 1024, true);
            int value;

            do
            {
                value = text.Read();
            }
            while (value >= 0 && (char.IsWhiteSpace((char)value) || value == '\uFEFF'));

            if (value == '<')
            {
                stream.Position = position;
                try
                {
                    using XmlReader xml = XmlReader.Create(stream, new XmlReaderSettings { CloseInput = false, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    xml.MoveToContent();
                    return xml.LocalName == "Report" && xml.NamespaceURI.Length == 0 ? TemplateFormat.Frx : TemplateFormat.Xml;
                }
                catch (XmlException) { return TemplateFormat.Xml; }
            }

            return value switch
            {
                '{' or '[' => TemplateFormat.Json,
                _ => TemplateFormat.Auto,
            };
        }
        finally
        {
            stream.Position = position;
        }
    }
}

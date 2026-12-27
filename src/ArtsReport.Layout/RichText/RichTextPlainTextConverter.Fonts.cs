using System.Text;

namespace ArtsReport.Layout;

public static partial class RichTextPlainTextConverter
{
    /// <summary>只在真实fonttbl目标内接收字体元数据；嵌套备用名/嵌入数据不覆盖主字体名称。</summary>
    private static void ReadFontControl(string word, int? parameter, ref RtfState state, Dictionary<int, RtfFontDefinition> fonts)
    {
        if (word.Equals("fonttbl", StringComparison.OrdinalIgnoreCase) && !state.Ignorable)
        { state.InFontTable = true; state.Ignorable = true; return; }
        if (!state.InFontTable || state.SkipFontName) return;
        if (IgnoredDestinations.Contains(word) && !word.Equals("fonttbl", StringComparison.OrdinalIgnoreCase))
        { state.SkipFontName = true; return; }
        switch (word.ToLowerInvariant())
        {
            case "f" when parameter is >= 0:
                state.FontIndex = parameter.Value;
                state.FontDefinition = new(state.CodePage); fonts[parameter.Value] = state.FontDefinition;
                break;
            case "fcharset" when state.FontDefinition is { } font:
                font.CharsetCodePage = CharsetCodePage(parameter ?? 1);
                break;
            case "cpg" when state.FontDefinition is { } font:
                font.ExplicitCodePage = parameter ?? 0;
                break;
            case "falt": case "fname": case "panose": case "fontemb": case "fontfile":
                state.SkipFontName = true;
                break;
        }
    }

    /// <summary>字体表仍是忽略正文的目标，但当前未封口的主字体名称需要收集字符。</summary>
    private static bool CanReadFontName(RtfState state) => !state.Suppressed && state.Alternative is null
        && state.InFontTable && !state.SkipFontName && state.FontDefinition is { IsSealed: false };

    /// <summary>当前解析专属字体定义，名称字节延迟解码，未使用的非法字体代码页不会阻断正文。</summary>
    private sealed class RtfFontDefinition(int documentCodePage)
    {
        private readonly List<FontNamePart> _name = [];
        private string? _family;
        private bool _familyRead;
        /// <summary>原文未转义分号已终止主名称，后续空白不再进入名称。</summary>
        internal bool IsSealed { get; set; }
        /// <summary>fcharset映射的编码；空值表示继承文档。</summary>
        internal int? CharsetCodePage { get; set; }
        /// <summary>字体显式cpg覆盖；非法值保持到实际解码时诊断。</summary>
        internal int? ExplicitCodePage { get; set; }
        /// <summary>仅表示字体覆盖，正文仍可继承当前位置的文档编码。</summary>
        internal int? CodePage => ExplicitCodePage ?? CharsetCodePage;

        /// <summary>保存词法管线已经解释的Unicode文字，不重新解析控制字。</summary>
        internal void AppendText(string text) => _name.Add(new(text, null));
        /// <summary>复制当前名称字节，防止外部复用缓冲区时改写名称。</summary>
        internal void AppendBytes(List<byte> bytes) => _name.Add(new(null, bytes.ToArray()));

        /// <summary>复用正文的严格解码器；Unicode控制字已由唯一词法管线处理，不另写一套字体名解析器。</summary>
        internal string? GetFamily()
        {
            if (_familyRead) return _family;
            Dictionary<int, Encoding> encodings = [];
            StringBuilder result = new();
            foreach (var part in _name)
                result.Append(part.Text ?? DecodeRtfBytes(new List<byte>(part.Bytes!), CodePage ?? documentCodePage, encodings));
            string value = result.ToString().Trim();
            _family = value.Length == 0 ? null : value; _familyRead = true; return _family;
        }
    }

    /// <summary>保留Unicode片段或原始字节，直到实际字体被引用才按完整元数据解码。</summary>
    private sealed record FontNamePart(string? Text, byte[]? Bytes);
}

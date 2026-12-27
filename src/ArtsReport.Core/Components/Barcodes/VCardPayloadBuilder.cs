using System.Text;

namespace ArtsReport.Core;

/// <summary>
/// 定义 vCard 名片二维码规范版本，对标 FastReport 2027.1 的 vCard 3.0 / 4.0 载荷构建能力。
/// </summary>
public enum VCardVersion
{
    /// <summary>RFC 2426 vCard 3.0。</summary>
    V30 = 3,

    /// <summary>RFC 6350 vCard 4.0。</summary>
    V40 = 4,
}

/// <summary>
/// 提供标准 vCard 3.0 / 4.0 名片文本构建器，可直接作为 QR Code 条码值使用。
/// </summary>
public sealed class VCardPayloadBuilder
{
    /// <summary>获取或设置名片版本；默认 vCard 4.0。</summary>
    public VCardVersion Version { get; set; } = VCardVersion.V40;

    /// <summary>获取或设置姓氏。</summary>
    public string? LastName { get; set; }

    /// <summary>获取或设置名字。</summary>
    public string? FirstName { get; set; }

    /// <summary>获取或设置完整显示名称（FN）；为空时自动由姓名组合。</summary>
    public string? FormattedName { get; set; }

    /// <summary>获取或设置公司或组织名称。</summary>
    public string? Organization { get; set; }

    /// <summary>获取或设置职位头衔。</summary>
    public string? Title { get; set; }

    /// <summary>获取或设置联系电话。</summary>
    public string? Phone { get; set; }

    /// <summary>获取或设置电子邮箱。</summary>
    public string? Email { get; set; }

    /// <summary>获取或设置网址。</summary>
    public string? Url { get; set; }

    /// <summary>获取或设置街道地址。</summary>
    public string? Street { get; set; }

    /// <summary>获取或设置城市。</summary>
    public string? City { get; set; }

    /// <summary>获取或设置邮政编码。</summary>
    public string? PostalCode { get; set; }

    /// <summary>获取或设置国家或地区。</summary>
    public string? Country { get; set; }

    /// <summary>获取或设置备注。</summary>
    public string? Note { get; set; }

    /// <summary>
    /// 构建符合 RFC 2426 (3.0) 或 RFC 6350 (4.0) 规范的 vCard 字符串。
    /// </summary>
    /// <returns>可直接用于 QR Code 编码的 vCard 文本。</returns>
    public string Build()
    {
        if (!Enum.IsDefined(Version)) throw new InvalidOperationException("请选择 vCard 3.0 或 4.0。");
        if (new[] { Phone, Email, Url }.Any(field => field?.Any(char.IsControl) == true))
            throw new InvalidOperationException("电话、电子邮箱和网址不可包含换行符或控制字符。");
        string fn = !string.IsNullOrWhiteSpace(FormattedName)
            ? FormattedName.Trim()
            : string.Join(" ", new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
        if (string.IsNullOrWhiteSpace(fn))
        {
            throw new InvalidOperationException("构建 vCard 载荷时至少需要提供 FormattedName、FirstName 或 LastName。");
        }

        StringBuilder sb = new();
        sb.Append("BEGIN:VCARD\r\n");
        sb.Append(Version == VCardVersion.V30 ? "VERSION:3.0\r\n" : "VERSION:4.0\r\n");
        sb.Append($"N:{Escape(LastName)};{Escape(FirstName)};;;\r\n");
        sb.Append($"FN:{Escape(fn)}\r\n");
        if (!string.IsNullOrWhiteSpace(Organization)) sb.Append($"ORG:{Escape(Organization)}\r\n");
        if (!string.IsNullOrWhiteSpace(Title)) sb.Append($"TITLE:{Escape(Title)}\r\n");
        if (!string.IsNullOrWhiteSpace(Phone))
        {
            string telPrefix = Version == VCardVersion.V30 ? "TEL;TYPE=CELL:" :
                Phone.TrimStart().StartsWith('+') && Phone.All(c => char.IsAsciiDigit(c) || "+-.()".Contains(c))
                    ? "TEL;TYPE=cell;VALUE=uri:tel:" : "TEL;TYPE=cell;VALUE=text:";
            sb.Append($"{telPrefix}{Phone.Trim()}\r\n");
        }
        if (!string.IsNullOrWhiteSpace(Email)) sb.Append($"EMAIL:{Escape(Email.Trim())}\r\n");
        if (!string.IsNullOrWhiteSpace(Url)) sb.Append($"URL:{Url.Trim()}\r\n");
        if (!string.IsNullOrWhiteSpace(Street) || !string.IsNullOrWhiteSpace(City) ||
            !string.IsNullOrWhiteSpace(PostalCode) || !string.IsNullOrWhiteSpace(Country))
        {
            sb.Append($"ADR:;;{Escape(Street)};{Escape(City)};;{Escape(PostalCode)};{Escape(Country)}\r\n");
        }
        if (!string.IsNullOrWhiteSpace(Note)) sb.Append($"NOTE:{Escape(Note)}\r\n");
        sb.Append("END:VCARD");
        return Fold(sb.ToString());
    }

    /// <summary>以 UTF-8 字节计数，续行以空格开头。不能在多字节字符或代理项对之间换行。</summary>
    /// <param name="content">已完成字段转义的逻辑行。</param>
    /// <returns>每个物理行不超过 75 字节、以 CRLF 结束的名片文本。</returns>
    private static string Fold(string content)
    {
        var result = new StringBuilder(content.Length);
        foreach (string line in content.Split("\r\n", StringSplitOptions.None))
        {
            int count = 0;
            foreach (Rune rune in line.EnumerateRunes())
            {
                if (count + rune.Utf8SequenceLength > 75)
                {
                    result.Append("\r\n ");
                    count = 1;
                }
                result.Append(rune.ToString());
                count += rune.Utf8SequenceLength;
            }
            result.Append("\r\n");
        }
        return result.ToString();
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal);
    }
}

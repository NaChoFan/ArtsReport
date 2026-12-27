using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Tests.Barcodes;

/// <summary>使用中文及非基本平面字符验证名片二维码换行和字段边界。</summary>
public sealed class ContactQrTests
{
    /// <summary>检查单行的 UTF-8 字节预算和续行还原后的字段值。</summary>
    /// <param name="version">vCard 标准版本。</param>
    [Theory]
    [InlineData(VCardVersion.V30)]
    [InlineData(VCardVersion.V40)]
    public void FoldsWithoutSplittingRunes(VCardVersion version)
    {
        string name = string.Concat(Enumerable.Repeat("名𠮷", 50));
        var card = new VCardPayloadBuilder { Version = version, FormattedName = name, Note = "甲\r乙\n丙\r\n丁" }.Build();
        Assert.EndsWith("END:VCARD\r\n", card);
        Assert.All(card.Split("\r\n"), line => Assert.InRange(Encoding.UTF8.GetByteCount(line), 0, 75));
        Assert.Contains("FN:" + name + "\r\n", card.Replace("\r\n ", ""));
        Assert.Contains(@"NOTE:甲\n乙\n丙\n丁", card);
    }

    /// <summary>单行属性不能追加独立字段，普通本地号码使用文本类型。</summary>
    [Fact]
    public void SingleLinePropertiesCannotIntroduceExtraFields()
    {
        var card = new VCardPayloadBuilder { FormattedName = "林", Phone = "123 456" };
        Assert.Contains("VALUE=text:123 456", card.Build());
        card.Phone = "+123456789";
        Assert.Contains("VALUE=uri:tel:+123456789", card.Build());
        card.Url = "https://example.invalid\r\nEND:VCARD";
        Assert.Throws<InvalidOperationException>(() => card.Build());
        card.Url = null;
        card.Email = "a@example.invalid\nNOTE:其他";
        Assert.Throws<InvalidOperationException>(() => card.Build());
    }
}

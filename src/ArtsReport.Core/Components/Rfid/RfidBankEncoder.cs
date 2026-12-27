using System.Text;

namespace ArtsReport.Core;

/// <summary>统一校验模板中的 EPC 与用户区定义及实际行数据，拒绝截断、补零和不完整的 16 位字。</summary>
public static class RfidBankEncoder
{
    /// <summary>检查标签定义和没有绑定的静态值。动态数据在布局阶段再次检查。</summary>
    /// <param name="label">模板中的标签。</param>
    /// <exception cref="InvalidDataException">未配置有效数据区、来源冲突或静态值不符合编码约束。</exception>
    public static void ValidateDefinition(RFIDLabel label)
    {
        ArgumentNullException.ThrowIfNull(label);
        bool epc = ValidateBank(label.EpcBank, true, label.UseAdjustForEPC);
        bool user = ValidateBank(label.UserBank, false, false);
        if (!epc && !user) throw new InvalidDataException("RFID 标签至少需要一个非空的 EPC 或用户数据区。");
        if (!epc && label.UseAdjustForEPC) throw new InvalidDataException("未配置 EPC 时不能启用自动调整。");
    }

    /// <summary>把实际文字转换为仅含大写十六进制数字的字节串。</summary>
    /// <param name="bank">当前存储区定义。</param>
    /// <param name="value">静态值或当前行求值结果。</param>
    /// <param name="epc">是否为 EPC 区。</param>
    /// <param name="adjust">是否允许可变长 EPC。</param>
    /// <returns>符合长度与偏移要求的十六进制编码。</returns>
    /// <exception cref="InvalidDataException">字节、字长、容量或区域偏移非法。</exception>
    public static string Encode(RfidBank bank, string value, bool epc, bool adjust)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (string.IsNullOrEmpty(value) || value.Length > 512)
            throw new InvalidDataException("RFID 数据不能为空或超过 512 个字符。");
        string hex = bank.DataFormat switch
        {
            RfidBankFormat.Hex when value.All(Uri.IsHexDigit) => value.ToUpperInvariant(),
            RfidBankFormat.Ascii when value.All(c => c is >= ' ' and <= '~') => Convert.ToHexString(Encoding.ASCII.GetBytes(value)),
            _ => throw new InvalidDataException("RFID 数据必须为纯十六进制或可打印 ASCII。"),
        };
        if (hex.Length % 4 != 0) throw new InvalidDataException("RFID 存储区数据必须由完整的 16 位字组成。");
        if (epc && (bank.Offset != 2 || (adjust ? hex.Length > 124 : hex.Length != 24)))
            throw new InvalidDataException("RFID EPC 自第 2 字开始，默认要求 96 位，自动调整时允许 1 至 31 个字。");
        if (!epc && (bank.Offset is < 0 or > 65535 || hex.Length > 512 || bank.Offset + hex.Length / 4 > 65536))
            throw new InvalidDataException("RFID 用户区最多允许 256 字节，偏移与结束位置必须在支持的字范围内。");
        return hex;
    }

    /// <summary>检查单区配置，动态来源缺值时不能回退到静态数据。</summary>
    /// <param name="bank">目标区。</param>
    /// <param name="epc">是否为 EPC 区。</param>
    /// <param name="adjust">是否启用 EPC 变长编码。</param>
    /// <returns>是否配置了静态数据或绑定。</returns>
    private static bool ValidateBank(RfidBank? bank, bool epc, bool adjust)
    {
        if (bank is null || !Enum.IsDefined(bank.DataFormat) || (epc ? bank.Offset != 2 : bank.Offset is < 0 or > 65535))
            throw new InvalidDataException("RFID 存储区定义、格式或起始字偏移无效。");
        bool column = !string.IsNullOrWhiteSpace(bank.DataColumn);
        bool expression = !string.IsNullOrWhiteSpace(bank.Expression);
        if (column && expression) throw new InvalidDataException("RFID 同一区域不能同时指定数据列和表达式。");
        if (column || expression) return true;
        if (string.IsNullOrEmpty(bank.Data)) return false;
        Encode(bank, bank.Data, epc, adjust);
        return true;
    }
}

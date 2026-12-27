using System.Text.Json.Serialization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按当前数据行求值并校验后的 RFID 载荷。预览仅展示长度，不输出原始编码值。</summary>
public sealed class RfidLayoutContent
{
    /// <summary>解析当前标签两区数据，任何动态来源失败均中止准备，不复用上一行或静态示例。</summary>
    /// <param name="source">标签模板定义。</param>
    /// <param name="options">当前行及报表表达式上下文。</param>
    internal RfidLayoutContent(RFIDLabel source, ReportLayoutOptions options)
    {
        try
        {
            RfidBankEncoder.ValidateDefinition(source);
            UseAdjustForEPC = source.UseAdjustForEPC;
            EpcHex = Resolve(source.EpcBank, true, UseAdjustForEPC, options);
            UserHex = Resolve(source.UserBank, false, false, options);
            UserOffset = source.UserBank.Offset;
        }
        catch (InvalidDataException error)
        {
            throw new ReportLayoutException($"RFID 标签 {source.Name} 无法准备。{error.Message}");
        }
    }

    /// <summary>已校验的 EPC 载荷，未配置时为空，不包含在通用 JSON 中。</summary>
    [JsonIgnore]
    public string? EpcHex { get; }

    /// <summary>已校验的用户区载荷，未配置时为空，不包含在通用 JSON 中。</summary>
    [JsonIgnore]
    public string? UserHex { get; }

    /// <summary>用户区的 16 位字偏移。</summary>
    public int UserOffset { get; }

    /// <summary>是否按 EPC 数据长度自动调整 PC 位。</summary>
    public bool UseAdjustForEPC { get; }

    /// <summary>给预览器的非敏感摘要。</summary>
    public string PreviewText => "RFID" + (EpcHex is null ? "" : $" · EPC {EpcHex.Length * 4} 位")
        + (UserHex is null ? "" : $" · 用户区 {UserHex.Length / 2} 字节");

    /// <summary>字段名只经行数据访问器读取。只有显式 Expression 才调用当前宿主的求值委托。</summary>
    /// <param name="bank">存储区配置。</param>
    /// <param name="epc">是否为 EPC 区。</param>
    /// <param name="adjust">是否允许可变长 EPC。</param>
    /// <param name="options">当前运行上下文。</param>
    /// <returns>已验证的十六进制数据，未使用时为空。</returns>
    private static string? Resolve(RfidBank bank, bool epc, bool adjust, ReportLayoutOptions options)
    {
        object? raw;
        if (!string.IsNullOrWhiteSpace(bank.DataColumn))
        {
            var context = options.ExecutionContext;
            string field = bank.DataColumn.Trim();
            if (!string.IsNullOrEmpty(context.CurrentDataSourceName) &&
                field.StartsWith(context.CurrentDataSourceName + ".", StringComparison.OrdinalIgnoreCase))
                field = field[(context.CurrentDataSourceName.Length + 1)..];
            raw = context.GetCurrentFieldValue(field);
        }
        else if (!string.IsNullOrWhiteSpace(bank.Expression))
            raw = options.EvaluateExpression?.Invoke(bank.Expression, options.ExecutionContext);
        else return string.IsNullOrEmpty(bank.Data) ? null : RfidBankEncoder.Encode(bank, bank.Data, epc, adjust);
        string value = raw switch
        {
            string text => text,
            byte[] bytes when bank.DataFormat == RfidBankFormat.Hex && bytes.Length <= 256 => Convert.ToHexString(bytes),
            _ => throw new InvalidDataException("RFID 数据绑定需要非空字符串或十六进制模式下的字节数组。"),
        };
        return RfidBankEncoder.Encode(bank, value, epc, adjust);
    }
}

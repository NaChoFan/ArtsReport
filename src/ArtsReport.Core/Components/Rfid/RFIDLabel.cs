namespace ArtsReport.Core;

/// <summary>定义用于标签制作的 Gen 2 RFID 编码对象。模板只保存待编码数据，不包含设备授权。</summary>
public sealed class RFIDLabel : ReportComponent
{
    /// <summary>电子产品代码区。偏移固定为第 2 个字，避免覆盖 CRC 和协议控制字。</summary>
    public RfidBank EpcBank { get; set; } = new() { Offset = 2 };

    /// <summary>可选的用户数据区，偏移以 16 位字为单位。</summary>
    public RfidBank UserBank { get; set; } = new();

    /// <summary>是否由支持该模式的设备按实际 EPC 长度自动调整 PC 位。关闭时要求 96 位 EPC。</summary>
    public bool UseAdjustForEPC { get; set; }
}

namespace FrxBusinessObjects.Models;

/// <summary>合成收费说明，不是患者真实账单。</summary>
internal sealed class ChargeLine
{
    /// <summary>合成明细文字。</summary>
    public string Label { get; init; } = "";
}

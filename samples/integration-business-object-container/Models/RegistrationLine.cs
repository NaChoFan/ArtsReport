namespace BusinessObjectContainer.Models;

/// <summary>合成费用明细。</summary>
internal sealed class RegistrationLine
{
    /// <summary>十进制金额，不经过double转换。</summary>
    public decimal Price { get; init; }
}

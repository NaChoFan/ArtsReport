namespace BusinessObjectLevel.Models;

/// <summary>合成挂号表头；宿主拥有行与明细集合。</summary>
internal sealed class RegistrationRow
{
    /// <summary>合成单据名称，前导零属于文本内容。</summary>
    public string Name { get; init; } = "";
    /// <summary>本次单据的直接集合明细，不共享其他表头的自然键。</summary>
    public RegistrationLine[] Lines { get; init; } = [];
}

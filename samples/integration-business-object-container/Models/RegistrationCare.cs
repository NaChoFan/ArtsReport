namespace BusinessObjectContainer.Models;

/// <summary>复杂属性不是一张数据表，仅作为访问明细的路径。</summary>
internal sealed class RegistrationCare
{
    /// <summary>属于该真实表头的集合明细。</summary>
    public RegistrationLine[] Lines { get; init; } = [];
}

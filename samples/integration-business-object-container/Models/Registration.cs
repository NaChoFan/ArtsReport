namespace BusinessObjectContainer.Models;

/// <summary>合成挂号表头。</summary>
internal sealed class Registration
{
    /// <summary>保留前导零的合成单据名称。</summary>
    public string Name { get; init; } = "";
    /// <summary>可以为空的复杂包装对象。</summary>
    public RegistrationCare? Care { get; init; }
}

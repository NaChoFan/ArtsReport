namespace FrxBusinessObjects.Models;

/// <summary>不含真实身份和业务自然键的合成挂号。</summary>
internal sealed class Registration
{
    /// <summary>保留前导零的合成名称。</summary>
    public string Name { get; init; } = "";
    /// <summary>业务明细集合，由对象图生成行出现身份。</summary>
    public ChargeLine[] Lines { get; init; } = [];
}

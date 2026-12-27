namespace ObjectSourceAot.Models;

/// <summary>未知业务值类型仍要求显式投影，不因为IsValueType就放行整个对象。</summary>
internal readonly record struct UnknownAmount(decimal Amount);

namespace ObjectSourceAot.Models;

/// <summary>用于验证未映射属性不会被反射的业务行。</summary>
internal sealed record Order(string Name, decimal Amount)
{
    /// <summary>如果解析器意外反射整个对象，应立即暴露失败。</summary>
    public string Unselected => throw new InvalidOperationException("不能反射未投影属性。");
}

namespace ObjectSourceAot.Models;

/// <summary>在AOT中不允许自动发现的复杂业务对象，getter计数必须保持零。</summary>
internal sealed class AotContainer
{
    internal static int Reads;
    /// <summary>即使类型元数据被保留，也不允许越过动态代码守护读取业务成员。</summary>
    public Order[] Care { get { Reads++; throw new InvalidOperationException("AOT不能读复杂对象图getter"); } }
}

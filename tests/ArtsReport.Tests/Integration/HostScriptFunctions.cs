namespace ArtsReport.Tests.Integration;

/// <summary>用于证明宿主业务程序集实际参与编译的纯函数夹具，不是生产API。</summary>
public static class HostScriptFunctions
{
    /// <summary>使用Decimal计算测试行金额，不访问I/O或外部状态。</summary>
    /// <param name="quantity">当前测试记录的数量。</param>
    /// <param name="price">当前测试记录的单价。</param>
    /// <returns>未作货币舍入的行金额。</returns>
    /// <exception cref="OverflowException">数量与单价的乘积超出十进制数值范围。</exception>
    public static decimal Total(decimal quantity, decimal price) => quantity * price;
}

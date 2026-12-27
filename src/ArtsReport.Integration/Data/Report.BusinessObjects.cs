using System.Collections;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>按初始属性层级注册具体类型业务集合及复杂属性内的集合后代；复用对象图整组预检、父子身份和延迟取数，不枚举首行猜类型。</summary>
    /// <param name="data">宿主拥有的强类型业务序列；注册与关闭不接管其Dispose。未知object/接口行、字典和裁剪未知DTO须使用显式投影。</param>
    /// <param name="name">稳定注册路径，例如Clinic.Orders；模板ReferenceName用于绑定，内部Name及已配置字段保持不变。</param>
    /// <param name="maxNestingLevel">初始属性发现层级，根为1，复杂属性和集合均消耗一层，范围1到16；已有模板更深的路径仍发现所需层级，不能据此截断明细。</param>
    /// <remarks>
    /// 新数据源保持禁用，由宿主显式启用；同域重注册保留模板启用状态。两参数RegisterData仍为原平面注册，不改变旧调用语义。
    /// 当前覆盖具体DTO属性链中的集合，不支持未知object/接口容器猜测、商业类型描述器或全局转换事件，不表示FastReport原类型二进制兼容。
    /// </remarks>
    public void RegisterData(IEnumerable data, string name, int maxNestingLevel)
    {
        ThrowIfDisposed();
        if (maxNestingLevel is < 1 or > 16)
            throw new ArgumentOutOfRangeException(nameof(maxNestingLevel), "业务对象初始集合层级必须为1到16。");
        // 唯一图注册核心负责预检后提交；此入口不能另建绑定字典或复制派生退役逻辑。
        RegisterObjectGraph(data, name, maxNestingLevel);
    }
}

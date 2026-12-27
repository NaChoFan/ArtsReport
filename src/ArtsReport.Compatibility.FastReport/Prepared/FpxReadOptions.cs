namespace ArtsReport.Compatibility.FastReport;

/// <summary>原生FPX的XML结构读取限额；只处理宿主提供的流，不获取外部资源、装载类型或执行脚本。</summary>
public sealed class FpxReadOptions
{
    /// <summary>输入及解压后XML各自的字节上限，默认64MiB；须大于0，压缩承载自动识别Gzip且只解一层。</summary>
    public int MaximumBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>XML元素深度上限，根为1；默认64，允许1至256，不能无限递归展开。</summary>
    public int MaximumDepth { get; set; } = 64;

    /// <summary>输入XML节点（含属性/正文）及展开对象分别允许的最大数量，默认200000，须大于0。</summary>
    public int MaximumNodes { get; set; } = 200_000;

    /// <summary>准备页展开后的类型名、属性名/值及直接正文上限，默认64×1024×1024个UTF-16代码单元，防止别名差量放大。</summary>
    public long MaximumExpandedCharacters { get; set; } = 64 * 1024 * 1024;
}

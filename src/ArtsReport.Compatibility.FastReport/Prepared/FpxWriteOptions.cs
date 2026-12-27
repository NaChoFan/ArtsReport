namespace ArtsReport.Compatibility.FastReport;

/// <summary>单次准备文件保存策略，不改变模板、实例或进程全局设置。</summary>
public sealed class FpxWriteOptions
{
    /// <summary>是否以单层Gzip承载FPX XML；默认false保持旧输出。压缩前后各自遵守既有64MiB预算，不代表完整商业FPX互读。</summary>
    public bool Compress { get; set; }
}

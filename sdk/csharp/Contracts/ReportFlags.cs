namespace ArtsReport.NativeSdk;

/// <summary>单次报表调用的显式授权，与公共头文件 ar_flags 对齐。</summary>
[Flags]
public enum ReportFlags
{
    /// <summary>不传样本，不执行脚本。</summary>
    None = 0,
    /// <summary>将已注册的样本传给设计器。</summary>
    DesignSample = 1,
    /// <summary>允许执行本次可信模板的脚本。</summary>
    TrustedScript = 2,
    /// <summary>仅与可信脚本和显式指定的宿主信任域组合使用。</summary>
    ReuseTrustedHost = 4
}

namespace ArtsReport.Core;

/// <summary>表示 SQL 查询或存储过程的数据参数定义。</summary>
public sealed class ReportDataParameter
{
    /// <summary>获取或设置参数名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置参数数据类型名称。</summary>
    public string DataType { get; set; } = "String";

    /// <summary>获取或设置参数值表达式，通常引用报表参数。</summary>
    public string? Expression { get; set; }

    /// <summary>获取或设置参数默认文本值。</summary>
    public string? DefaultValue { get; set; }

    /// <summary>获取或设置参数长度；零表示沿用驱动默认，-1 表示支持该约定的 Provider 的 MAX 类型。</summary>
    public int Size { get; set; }

    /// <summary>获取或设置数值参数总位数；空值表示不覆盖驱动推断，实际范围由 Provider 验证。</summary>
    public byte? Precision { get; set; }

    /// <summary>获取或设置数值参数小数位数；空值不覆盖驱动默认，显式零表示无小数位。</summary>
    public byte? Scale { get; set; }

    /// <summary>获取或设置输入、输出、输入输出或返回值方向；默认只输入。</summary>
    public System.Data.ParameterDirection Direction { get; set; } = System.Data.ParameterDirection.Input;
}

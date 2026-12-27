namespace ArtsReport.Data.Greenplum;

/// <summary>受控查询允许的单列比较操作。各个条件以 AND 连接，不能传入任意 SQL 片段。</summary>
public enum GreenplumComparison
{
    /// <summary>列等于指定值。</summary>
    Equal,

    /// <summary>列不等于指定值。</summary>
    NotEqual,

    /// <summary>列小于指定值。</summary>
    LessThan,

    /// <summary>列小于或等于指定值。</summary>
    LessThanOrEqual,

    /// <summary>列大于指定值。</summary>
    GreaterThan,

    /// <summary>列大于或等于指定值。</summary>
    GreaterThanOrEqual,

    /// <summary>列为空，不使用值参数。</summary>
    IsNull,

    /// <summary>列非空，不使用值参数。</summary>
    IsNotNull,
}

namespace ArtsReport.Layout.Tables.ManualBuild;

/// <summary>固定构建模式解析出的设计行列索引和字段名称。不保存可执行代码或实际业务数据。</summary>
internal sealed class ManualTablePlan
{
    /// <summary>主表或唯一的明细数据源名。纯索引展开不要求数据源。</summary>
    internal string? Source { get; set; }

    /// <summary>当明细通过外部数据带限定时保存其主表名。</summary>
    internal string? Parent { get; set; }

    /// <summary>嵌套主从循环的从表名，非嵌套场景为空。</summary>
    internal string? Detail { get; set; }

    /// <summary>为真时每条记录生成一列，否则生成一行。</summary>
    internal bool ByColumn { get; set; }

    /// <summary>明细前输出的设计索引，可含上层主表行。</summary>
    internal List<int> Prefix { get; } = [];

    /// <summary>嵌套明细循环前的表头行索引。</summary>
    internal List<int> DetailHeaders { get; } = [];

    /// <summary>逐条重复的正文行或列索引。</summary>
    internal int Body { get; set; }

    /// <summary>明细后的合计和分隔行或列索引。</summary>
    internal List<int> Suffix { get; } = [];

    /// <summary>条件换页的直接字段和字面量，仅用于当前表的一条记录。</summary>
    internal (string Field, string Value)? Break { get; set; }

    /// <summary>数据字典展开时标题格与数据格的名称，按零号设计列重复。</summary>
    internal (string Header, string Body)? FieldCells { get; set; }

    /// <summary>自动列宽超过页面正文时按同一比例缩窄各列并重排行高。</summary>
    internal bool FitToPage { get; set; }

    /// <summary>非数据模式的横轴设计列号，保留重复索引和原始顺序。</summary>
    internal List<int> Columns { get; } = [];

    /// <summary>非数据模式的纵轴设计行号，保留重复索引和原始顺序。</summary>
    internal List<int> Rows { get; } = [];

    /// <summary>乘法表的两个循环计数器名称，分别对应列和行。</summary>
    internal (string Column, string Row)? Counters { get; set; }
}

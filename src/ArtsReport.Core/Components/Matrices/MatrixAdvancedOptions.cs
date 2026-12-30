using System.Text.Json.Serialization;

namespace ArtsReport.Core;

/// <summary>定义高级矩阵中的独立列轴、二级行及可选交互。只保存设计选项，不记录预览期间的排序、折叠选择或业务内容。</summary>
public sealed class MatrixAdvancedOptions
{
    /// <summary>获取或设置第二个独立列分组的字段表达式；为空只使用矩阵原有的列维度。</summary>
    public string? SecondaryExpression { get; set; }

    /// <summary>获取或设置并列分组中第一组动态列上方的标题。</summary>
    public string PrimaryTitle { get; set; } = "主分组";

    /// <summary>获取或设置并列分组中第二组动态列上方的标题。</summary>
    public string SecondaryTitle { get; set; } = "排名";

    /// <summary>获取或设置次轴分组、成员及小计表头的背景色。留空时继承主轴表头。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecondaryHeaderBackground { get; set; }

    /// <summary>获取或设置按首指标合计降序选取的分组数量；零表示全部。</summary>
    public int TopCount { get; set; }

    /// <summary>获取或设置是否在初始预览及打印时逐列显示排名内的成员。</summary>
    public bool ShowTopItems { get; set; } = true;

    /// <summary>获取或设置是否显示排名内所有成员的合计列。</summary>
    public bool ShowTopTotal { get; set; }

    /// <summary>获取或设置是否在初始预览及打印时逐列显示排名外的成员。</summary>
    public bool ShowOtherItems { get; set; }

    /// <summary>获取或设置是否在其他项后追加排名外成员的小计列。</summary>
    public bool ShowOtherTotal { get; set; } = true;

    /// <summary>获取或设置排名外成员的汇总标题，不含自动附加的成员个数。</summary>
    public string OtherTitle { get; set; } = "其他";

    /// <summary>获取或设置排名外小计表头的四边留白，单位毫米。为空时继承列标题，左侧留白可容纳折叠按钮。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReportPadding? OtherHeaderPadding { get; set; }

    /// <summary>获取或设置阶梯行在父标题末尾附加子分组数量。</summary>
    public bool ShowItemCount { get; set; }

    /// <summary>获取或设置每组内的阶梯明细按排序结果从一开始编号。</summary>
    public bool NumberChildren { get; set; }

    /// <summary>获取或设置二级行初始是否折叠。小计及总计始终按全部记录计算。</summary>
    public bool CollapseChildren { get; set; }

    /// <summary>获取或设置预览时是否允许逐组展开和收起子行。</summary>
    public bool AllowRowCollapse { get; set; }

    /// <summary>获取或设置预览时是否可折叠动态列或切换排名分组的成员显示。</summary>
    public bool AllowColumnCollapse { get; set; }

    /// <summary>获取或设置预览时是否可点击列标题切换行排序，或点击行标题按该行数值重排列。</summary>
    public bool AllowSort { get; set; }

    /// <summary>获取或设置同页用于按首级行标题切换顺序的独立单格按钮名称。</summary>
    public string? SortButtonName { get; set; }

    /// <summary>获取或设置是否以列总额为分母，将明细单元格显示为占比进度条。</summary>
    public bool ShowProgress { get; set; }

    /// <summary>获取或设置进度条填充色。</summary>
    public string ProgressColor { get; set; } = "#97BDFD";

    /// <summary>获取或设置是否在总计行前显示各列原始指标值按数据顺序形成的迷你折线图。</summary>
    public bool ShowTrend { get; set; }

    /// <summary>获取或设置迷你趋势行的物理高度，单位毫米。</summary>
    public double TrendHeight { get; set; } = 19.5;

    /// <summary>获取或设置动态列超出纸面宽度后是否在本页下方继续排印。</summary>
    public bool Wrapped { get; set; }

    /// <summary>获取或设置折行面板间距，单位毫米。</summary>
    public double WrappedGap { get; set; }

    /// <summary>为属性面板创建独立草稿，编辑过程中不改动已保存的配置。</summary>
    /// <returns>包含独立表头留白的选项副本。</returns>
    public MatrixAdvancedOptions Clone()
    {
        var result = (MatrixAdvancedOptions)MemberwiseClone();
        result.OtherHeaderPadding = OtherHeaderPadding?.Clone();
        return result;
    }
}

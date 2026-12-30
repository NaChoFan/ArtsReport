using ArtsReport.Core;

namespace ArtsReport.Layout.Tables.ManualBuild;

/// <summary>一条输出行或列的位置与记录快照，静态标题没有记录。</summary>
/// <param name="Index">从零开始的设计索引。</param>
/// <param name="Source">打印此行或列期间的当前表名。</param>
/// <param name="Record">仅在数据行列或主表区域中设置。</param>
/// <param name="Group">主表序号，用于确定合计重置边界。</param>
/// <param name="PageBreak">本行或本列前是否需要强制换页。</param>
internal readonly record struct ManualTableAxis(int Index, string? Source = null, ReportDataRow? Record = null, int Group = 0, bool PageBreak = false);

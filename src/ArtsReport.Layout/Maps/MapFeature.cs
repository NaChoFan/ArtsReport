using ArtsReport.Core;

namespace ArtsReport.Layout.Maps;

/// <summary>单个可绘制地物，坐标在读取阶段即完成投影。多部件保留相同标签和读数。</summary>
/// <param name="Kind">点、线或闭合区域对应的绘图类型。</param>
/// <param name="Label">只用作静态文本的名称。</param>
/// <param name="Value">可空的分析结果，无值区域以灰色显示。</param>
/// <param name="Points">按绘制次序排列的二维投影点。</param>
/// <param name="SourceIndex">原始地物序号，同一多部件区域的岛屿共用索引。</param>
/// <param name="SpatialKey">当前地物的原始空间键，仅供当前布局的明细跳转。</param>
internal sealed record MapFeature(ShapeKind Kind, string Label, double? Value, List<(double X, double Y)> Points, int SourceIndex, string SpatialKey);

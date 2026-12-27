namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存单页布局生成的原生表格计划；物化后不再访问或修改源模板。</summary>
internal sealed class OdsWorksheet
{
    /// <summary>获取同一布局几何边界网格，复用既有行列与合并计算。</summary>
    internal required XlsxLayoutGrid Grid { get; init; }
    /// <summary>获取已排序且互不重叠的内容锚点。</summary>
    internal required IReadOnlyList<OdsCell> Cells { get; init; }
    /// <summary>获取按源顺序登记的原生混合图层，不参与单元格占位冲突。</summary>
    internal IReadOnlyList<OdsDrawing> Drawings { get; init; } = [];
    /// <summary>获取顶部连续可重复打印的原生表头行数。</summary>
    internal int HeaderRows { get; init; }
    /// <summary>获取工作表稳定名称，用于内容和视图设置匹配。</summary>
    internal required string Name { get; init; }
    /// <summary>获取页面宽度，单位毫米；无页面文档使用A4。</summary>
    internal double Width { get; init; } = 210;
    /// <summary>获取页面高度，单位毫米；无页面文档使用A4。</summary>
    internal double Height { get; init; } = 297;
}

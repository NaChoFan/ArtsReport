namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>保存一个原生单元格占用的闭区间，坐标均为一基输出网格序号。</summary>
/// <param name="FirstRow">首行。</param>
/// <param name="LastRow">末行，不能小于首行。</param>
/// <param name="FirstColumn">首列。</param>
/// <param name="LastColumn">末列，不能小于首列。</param>
internal readonly record struct OdsCellRange(int FirstRow, int LastRow, int FirstColumn, int LastColumn);

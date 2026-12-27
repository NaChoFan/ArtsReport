namespace ArtsReport.Export.Excel;

/// <summary>保存单个工作表已经解析出的视图设置，统一传入写出入口，不修改共享导出选项。</summary>
/// <param name="FrozenRowCount">原生冻结行数；null自动识别该表表头，0关闭。</param>
/// <param name="FrozenColumnCount">原生冻结列数；null或0不冻结。</param>
/// <param name="TabColor">已验证的大写ARGB页签颜色；null不输出颜色。</param>
internal readonly record struct XlsxWorksheetSettings(int? FrozenRowCount, int? FrozenColumnCount, string? TabColor);

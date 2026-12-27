using System.ComponentModel;
using System.Globalization;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Integration;

/// <summary>桌面业务预览的单窗口导出设置。切换格式保留输入，输出时只解析目标格式使用的设置。</summary>
internal sealed class PreviewExportOptions : INotifyPropertyChanged
{
    private RenderFormat _format = RenderFormat.Pdf;

    /// <summary>可由产品渲染服务导出的报表格式。</summary>
    public static IReadOnlyList<RenderFormat> Formats { get; } = Array.AsReadOnly(Enum.GetValues<RenderFormat>());

    /// <summary>获取或设置本次导出的格式。</summary>
    public RenderFormat Format
    {
        get => _format;
        set
        {
            if (_format == value) return;
            _format = value;
            PropertyChanged?.Invoke(this, new(nameof(Format)));
            PropertyChanged?.Invoke(this, new(nameof(Extension)));
            PropertyChanged?.Invoke(this, new(nameof(IsSpreadsheet)));
            PropertyChanged?.Invoke(this, new(nameof(IsXlsx)));
        }
    }

    /// <summary>建议文件扩展名，不包含分隔点。</summary>
    public string Extension => Format.ToString().ToLowerInvariant();

    /// <summary>是否支持工作表冻结行列。</summary>
    public bool IsSpreadsheet => IsXlsx || Format == RenderFormat.Ods;

    /// <summary>是否显示 XLSX 的专有绘图与打印选项。</summary>
    public bool IsXlsx => Format == RenderFormat.Xlsx;

    /// <summary>顶部冻结行数。留空采用格式默认值。</summary>
    public string FrozenRows { get; set; } = "";

    /// <summary>左侧冻结列数。留空采用格式默认值。</summary>
    public string FrozenColumns { get; set; } = "";

    /// <summary>逐表设置。每行依次填写从一开始的表号、冻结行数和列数，用逗号隔开。</summary>
    public string SheetOverrides { get; set; } = "";

    /// <summary>是否按一张纸缩放每页。</summary>
    public bool FitToPage { get; set; }

    /// <summary>是否用绘图覆盖层保留显式单元格留白。</summary>
    public bool CellPaddingOverlay { get; set; }

    /// <summary>是否用绘图文本框保留富文本样式。</summary>
    public bool RichTextAsDrawing { get; set; }

    /// <summary>格式切换后通知界面刷新文件名和设置区。</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>按当前设置导出窗口中已经核对过的整单或断打页。</summary>
    internal Task ExportAsync(Report report, ReportLayoutDocument layout, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return report.ExportPreviewAsync(layout, Format, CreateOptions(), path, token);
    }

    /// <summary>生成独立选项，不向非表格导出器传递冻结设置，也不开放公式执行。</summary>
    internal object? CreateOptions()
    {
        if (!IsSpreadsheet) return null;
        int? rows = ReadCount(FrozenRows, "冻结行数"), columns = ReadCount(FrozenColumns, "冻结列数");
        Dictionary<int, XlsxFreezePaneOptions> sheets = [];
        foreach (string line in SheetOverrides.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Replace('，', ',').Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length != 3 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int sheet) || sheet < 1)
                throw new FormatException("逐表设置每行填写表号、行数、列数，用逗号分隔。表号从 1 开始。");
            if (!sheets.TryAdd(sheet, new()
                {
                    FrozenRowCount = ReadCount(fields[1], $"第 {sheet} 表冻结行数"),
                    FrozenColumnCount = ReadCount(fields[2], $"第 {sheet} 表冻结列数"),
                }))
                throw new FormatException($"第 {sheet} 表重复设置了冻结行列。");
        }

        if (IsXlsx) return new XlsxExportOptions
        {
            FrozenRowCount = rows,
            FrozenColumnCount = columns,
            WorksheetFreezePanes = sheets,
            FitToPage = FitToPage,
            RichTextAsDrawing = RichTextAsDrawing,
            CellPaddingMode = CellPaddingOverlay ? XlsxCellPaddingMode.DrawingOverlay : XlsxCellPaddingMode.Reject,
        };
        return new OdsExportOptions
        {
            FrozenRowCount = rows ?? 0,
            FrozenColumnCount = columns ?? 0,
            WorksheetFreezePanes = sheets.ToDictionary(pair => pair.Key, pair => new OdsFreezePaneOptions
            {
                FrozenRowCount = pair.Value.FrozenRowCount ?? 0,
                FrozenColumnCount = pair.Value.FrozenColumnCount ?? 0,
            }),
        };
    }

    /// <summary>区分留空与显式零，工作表尺寸上限由格式导出器校验。</summary>
    private static int? ReadCount(string text, string field)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            ? count : throw new FormatException($"{field}请填写非负整数或留空。");
    }
}

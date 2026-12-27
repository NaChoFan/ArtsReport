using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Data.GoogleSheets;

/// <summary>宿主授权的单个 Google Sheets 工作表矩形区域。模板只能引用数据源名称，无权构造请求地址。</summary>
public sealed class GoogleSheetsRange
{
    private readonly string _unquotedRange;
    private readonly string _quotedRange;

    /// <summary>校验独立的文件标识、工作表名和有界 A1 区域。区域最多 10 万个单元格，配置时不发请求。</summary>
    /// <param name="sourceName">对应的模板 REST 数据源名称，按原始大小写匹配。</param>
    /// <param name="spreadsheetId">宿主批准的表格文件标识，不接收 URL。</param>
    /// <param name="sheetName">单个工作表的原始标题，无需自行加引号。</param>
    /// <param name="firstCell">左上角单元格，例如 A1。</param>
    /// <param name="lastCell">右下角单元格，例如 D100，包含在授权区域内。</param>
    /// <param name="columns">按列顺序命名，项数必须与区域宽度一致。省略时将首行作为唯一的字段名行。</param>
    /// <exception cref="ArgumentException">标识、工作表名、矩形范围或列配置无效。</exception>
    public GoogleSheetsRange(string sourceName, string spreadsheetId, string sheetName,
        string firstCell, string lastCell, IEnumerable<string>? columns = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(spreadsheetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (spreadsheetId.Length > 256 || spreadsheetId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new ArgumentException("仅接受单个 Google 表格文件标识。", nameof(spreadsheetId));
        if (sheetName.Length > 100 || sheetName.Any(c => char.IsControl(c) || "[]:*?/\\".Contains(c)))
            throw new ArgumentException("工作表标题包含不支持的字符或长度超过限制。", nameof(sheetName));

        var first = ParseCell(firstCell);
        var last = ParseCell(lastCell);
        Width = last.Column - first.Column + 1;
        Height = last.Row - first.Row + 1;
        if (Width <= 0 || Height <= 0 || (long)Width * Height > 100_000)
            throw new ArgumentException("必须使用从左上到右下且不超过十万个单元格的区域。", nameof(lastCell));
        if (columns is not null)
        {
            string[] names = columns.Take(Width + 1).ToArray();
            if (!ValidColumns(names, Width)) throw new ArgumentException("列名必须齐全、非空且不重复。", nameof(columns));
            Columns = names;
        }
        SourceName = sourceName;
        string cells = $"{firstCell.ToUpperInvariant()}:{lastCell.ToUpperInvariant()}";
        // Google A1 标记中单引号需要双写。整个区域作为单个路径参数编码，不能拼入模板文本。
        _quotedRange = $"'{sheetName.Replace("'", "''", StringComparison.Ordinal)}'!{cells}";
        _unquotedRange = $"{sheetName}!{cells}";
        RequestUri = new Uri($"https://sheets.googleapis.com/v4/spreadsheets/{spreadsheetId}/values/{Uri.EscapeDataString(_quotedRange)}" +
            "?majorDimension=ROWS&valueRenderOption=UNFORMATTED_VALUE&dateTimeRenderOption=SERIAL_NUMBER");
    }

    /// <summary>获取模板可引用的逻辑数据源名。</summary>
    public string SourceName { get; }

    /// <summary>获取授权区域的最大列数，含尾部空列。</summary>
    internal int Width { get; }

    /// <summary>获取授权区域的最大行数，使用首行列名时包含该行。</summary>
    internal int Height { get; }

    /// <summary>获取宿主提供的固定列名。为空时从首行读取列名。</summary>
    internal string[]? Columns { get; }

    /// <summary>获取只包含固定 Values API 主机和经过编码的授权区域的地址，永不放入令牌。</summary>
    internal Uri RequestUri { get; }

    /// <summary>生成只包含逻辑绑定的模板数据源，不写入工作表地址、表格标识和认证信息。</summary>
    /// <returns>可放入报表模型的独立 REST 数据源定义。</returns>
    public ReportDataSource CreateDataSource() => new()
    {
        Kind = ReportDataSourceKind.Rest, Name = SourceName,
        Fields = (Columns ?? []).Select(name => new ReportDataField { Name = name, DisplayName = name, DataType = "Object" }).ToList(),
    };

    /// <summary>核对 API 回显的完整范围，允许服务移除简单工作表名外围的单引号。</summary>
    /// <param name="range">值区域响应中的原始 A1 范围。</param>
    /// <returns>区域与批准的表名、起止单元格完全一致时返回真。</returns>
    internal bool Matches(string? range) => range == _quotedRange || range == _unquotedRange;

    /// <summary>列名必须完整且不会在忽略大小写的报表行字典中相互覆盖。</summary>
    /// <param name="names">宿主或首行提供的候选列名。</param>
    /// <param name="width">区域列数。</param>
    /// <returns>名称完整、无空白和重复列时返回真。</returns>
    internal static bool ValidColumns(string[] names, int width)
        => names.Length == width && !names.Any(string.IsNullOrWhiteSpace) &&
           names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == width;

    /// <summary>解析单个 A1 地址。列为 A 至 ZZZ，行号必须为正整数，拒绝开放范围、命名区域和附加查询。</summary>
    /// <param name="address">不带工作表前缀的单元格名称。</param>
    /// <returns>从一开始计数的行、列序号。</returns>
    /// <exception cref="ArgumentException">地址包含多余符号、缺少行列或数值越界。</exception>
    private static (int Row, int Column) ParseCell(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        int letters = 0, column = 0;
        while (letters < address.Length && letters < 3 && char.IsAsciiLetter(address[letters]))
        {
            column = column * 26 + char.ToUpperInvariant(address[letters]) - 'A' + 1;
            letters++;
        }
        if (letters == 0 || letters >= address.Length || address[letters] == '0' ||
            !int.TryParse(address.AsSpan(letters), NumberStyles.None, CultureInfo.InvariantCulture, out int row) || row <= 0 ||
            address.Length != letters + row.ToString(CultureInfo.InvariantCulture).Length)
            throw new ArgumentException("请使用不带工作表名称的单个 A1 单元格地址。", nameof(address));
        return (row, column);
    }
}

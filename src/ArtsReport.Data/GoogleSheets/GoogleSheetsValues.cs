using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Data.GoogleSheets;

/// <summary>把 Google Sheets 的行优先 ValueRange 还原为报表表格，保留布尔、数值、字符串和空单元格。</summary>
internal static class GoogleSheetsValues
{
    /// <summary>校验服务回显的范围、维度和行列边界。响应非法时不交付部分结果。</summary>
    /// <param name="range">发起请求时的宿主授权范围。</param>
    /// <param name="payload">已限制大小的 UTF-8 响应。</param>
    /// <param name="token">逐行检查的取消令牌。</param>
    /// <returns>仅包含 API 实际返回行的报表数据表。</returns>
    /// <exception cref="ReportDataSourceException">响应无效、边界越界或包含不支持的内容。</exception>
    /// <exception cref="OperationCanceledException">读取期间收到取消请求。</exception>
    internal static ReportDataTable Read(GoogleSheetsRange range, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 5 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("range", out var name) || name.ValueKind != JsonValueKind.String || !range.Matches(name.GetString()) ||
            !root.TryGetProperty("majorDimension", out var dimension) || dimension.ValueKind != JsonValueKind.String || !dimension.ValueEquals("ROWS"))
            throw new ReportDataSourceException("Google Sheets 返回的区域或行列方向与请求不一致。");

        var table = new ReportDataTable { Name = range.SourceName };
        // 全空区域的响应可省略 values。末尾省略的整行不应制造空白记录。
        if (!root.TryGetProperty("values", out var values)) return table;
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > range.Height)
            throw new ReportDataSourceException("Google Sheets 返回的行数或格式与授权区域不一致。");

        string[]? columns = range.Columns;
        foreach (JsonElement row in values.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() > range.Width)
                throw new ReportDataSourceException("Google Sheets 返回的列数或格式与授权区域不一致。");
            if (columns is null)
            {
                columns = row.EnumerateArray().Select(cell => cell.ValueKind == JsonValueKind.String ? cell.GetString()!.Trim() : "").ToArray();
                if (!GoogleSheetsRange.ValidColumns(columns, range.Width))
                    throw new ReportDataSourceException("Google Sheets 首行需要与区域列数一致、非空且唯一的文字列名。");
                continue;
            }

            Dictionary<string, object?> fields = new(columns.Length, StringComparer.OrdinalIgnoreCase);
            int index = 0;
            foreach (var cell in row.EnumerateArray())
                fields.Add(columns[index++], ReadCell(cell));
            // Values API 会裁掉行尾连续空单元格，按已授权的列名补 null，避免字段错位。
            while (index < columns.Length) fields.Add(columns[index++], null);
            table.Rows.Add(new ReportDataRow(fields));
        }
        token.ThrowIfCancellationRequested();
        return table;
    }

    /// <summary>保留值本身的类型。日期序号仍为数值，公式文本不进入脚本或表达式解析。</summary>
    /// <param name="cell">未格式化的单元格值。</param>
    /// <returns>可放入运行时数据行的标量或空值。</returns>
    /// <exception cref="ReportDataSourceException">收到嵌套结构或非有限数字。</exception>
    private static object? ReadCell(JsonElement cell) => cell.ValueKind switch
    {
        JsonValueKind.String => cell.GetString(),
        JsonValueKind.Number when cell.TryGetInt64(out long integer) => integer,
        JsonValueKind.Number when cell.TryGetDouble(out double number) && double.IsFinite(number) => number,
        JsonValueKind.True or JsonValueKind.False => cell.GetBoolean(),
        JsonValueKind.Null => null,
        _ => throw new ReportDataSourceException("Google Sheets 返回了不支持的单元格内容。"),
    };
}

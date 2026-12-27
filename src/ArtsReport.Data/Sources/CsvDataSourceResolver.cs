using System.Text;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供符合 RFC 4180 的 CSV 数据源解析能力，支持引号转义、自定义分隔符、表头开关和声明字段类型转换。
/// </summary>
public sealed class CsvDataSourceResolver : IReportDataSourceResolver
{
    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Csv;
    }

    /// <inheritdoc />
    public async Task<ReportDataTable> ResolveAsync(
        ReportDataSource dataSource,
        ReportDataResolveOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        string csv = options.InlineCsvSources.TryGetValue(dataSource.Name, out string? inline)
            ? inline ?? throw new ReportDataSourceException($"数据源 {dataSource.Name} 的运行时 CSV 正文不能为 null。")
            : await ReadCsvAsync(dataSource, cancellationToken).ConfigureAwait(false);

        CsvParseOptions parseOptions = ParseQueryOptions(dataSource.Query, dataSource.Name);
        List<List<string>> records = ParseRecords(csv, parseOptions.Separator, cancellationToken);
        if (records.Count == 0)
        {
            return new ReportDataTable(dataSource.Name, []);
        }

        ReportFieldBindings fieldBindings = ReportFieldBindings.Create(dataSource, cancellationToken);
        string[] headers;
        int startIndex;
        if (parseOptions.HasHeader)
        {
            headers = BuildHeaders(records[0], parseOptions.TrimWhitespace);
            startIndex = 1;
        }
        else
        {
            headers = BuildGeneratedHeaders(records[0].Count, dataSource.Fields);
            startIndex = 0;
        }

        List<ReportDataRow> rows = [];
        for (int rowIndex = startIndex; rowIndex < records.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<string> record = records[rowIndex];
            Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);

            for (int colIndex = 0; colIndex < headers.Length; colIndex++)
            {
                string columnName = headers[colIndex];
                string rawValue = colIndex < record.Count ? record[colIndex] : string.Empty;
                if (parseOptions.TrimWhitespace) rawValue = rawValue.Trim();

                fieldBindings.Direct.TryGetValue(columnName, out ReportDataField? field);
                values[columnName] = TextScalarValueParser.Parse(rawValue, field, dataSource.Name);
            }

            foreach (ReportPathBinding pathBinding in fieldBindings.Paths)
            {
                if (values.TryGetValue(pathBinding.Path, out object? existing))
                {
                    object? parsed = existing is string text
                        ? TextScalarValueParser.Parse(text, pathBinding.Field, dataSource.Name)
                        : existing;
                    values[pathBinding.Path] = parsed;
                    if (pathBinding.BindAlias) values[pathBinding.Field.Name] = parsed;
                }
            }

            rows.Add(new ReportDataRow(values));
        }

        return new ReportDataTable(dataSource.Name, rows);
    }

    private static async Task<string> ReadCsvAsync(ReportDataSource dataSource, CancellationToken cancellationToken)
    {
        if (File.Exists(dataSource.Source))
        {
            return await File.ReadAllTextAsync(dataSource.Source, cancellationToken).ConfigureAwait(false);
        }

        return dataSource.Source;
    }

    private static string[] BuildHeaders(List<string> headerRow, bool trimWhitespace)
    {
        string[] headers = new string[headerRow.Count];
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headerRow.Count; i++)
        {
            string raw = trimWhitespace ? headerRow[i].Trim() : headerRow[i];
            if (i == 0 && raw.Length > 0 && raw[0] == '\uFEFF') raw = raw[1..];
            string name = string.IsNullOrWhiteSpace(raw) ? $"Column{i + 1}" : raw;
            if (!used.Add(name))
            {
                throw new ReportDataSourceException($"CSV 数据源包含重复表头列：{name}。");
            }

            headers[i] = name;
        }

        return headers;
    }

    private static string[] BuildGeneratedHeaders(int columnCount, List<ReportDataField> fields)
    {
        ReportDataField[] enabledFields = fields.Where(f => f.Enabled).ToArray();
        string[] headers = new string[columnCount];
        for (int i = 0; i < columnCount; i++)
        {
            headers[i] = i < enabledFields.Length && !string.IsNullOrWhiteSpace(enabledFields[i].Name)
                ? enabledFields[i].Name
                : $"Column{i + 1}";
        }

        return headers;
    }

    private static CsvParseOptions ParseQueryOptions(string? query, string sourceName)
    {
        char separator = ',';
        bool hasHeader = true;
        bool trimWhitespace = false;

        if (string.IsNullOrWhiteSpace(query))
        {
            return new CsvParseOptions(separator, hasHeader, trimWhitespace);
        }

        List<string> parts = SplitQueryOptions(query);
        foreach (string part in parts)
        {
            int eq = part.IndexOf('=');
            if (eq <= 0 || eq == part.Length - 1)
            {
                throw new ReportDataSourceException($"CSV 数据源 {sourceName} 的查询选项无效：{part}。");
            }

            string key = part[..eq].Trim();
            string value = part[(eq + 1)..].Trim();

            if (key.Equals("separator", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("delimiter", StringComparison.OrdinalIgnoreCase))
            {
                separator = ParseSeparator(value, sourceName);
            }
            else if (key.Equals("hasHeader", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("header", StringComparison.OrdinalIgnoreCase))
            {
                if (!bool.TryParse(value, out hasHeader))
                {
                    throw new ReportDataSourceException($"CSV 数据源 {sourceName} 的 hasHeader 选项必须为 true 或 false。");
                }
            }
            else if (key.Equals("trim", StringComparison.OrdinalIgnoreCase))
            {
                if (!bool.TryParse(value, out trimWhitespace))
                {
                    throw new ReportDataSourceException($"CSV 数据源 {sourceName} 的 trim 选项必须为 true 或 false。");
                }
            }
            else
            {
                throw new ReportDataSourceException($"CSV 数据源 {sourceName} 包含不支持的查询选项：{key}。");
            }
        }

        return new CsvParseOptions(separator, hasHeader, trimWhitespace);
    }

    private static List<string> SplitQueryOptions(string query)
    {
        List<string> parts = [];
        int start = 0;
        for (int i = 0; i < query.Length; i++)
        {
            if (query[i] != ';') continue;
            // 允许 separator=;;hasHeader=false 将紧跟等号后的分号识别为分隔符字面值。
            if (i > start && query[i - 1] == '=') continue;
            string token = query[start..i].Trim();
            if (token.Length > 0) parts.Add(token);
            start = i + 1;
        }

        if (start < query.Length)
        {
            string tail = query[start..].Trim();
            if (tail.Length > 0) parts.Add(tail);
        }

        return parts;
    }

    private static char ParseSeparator(string value, string sourceName)
    {
        if (value.Equals("\\t", StringComparison.Ordinal) || value.Equals("tab", StringComparison.OrdinalIgnoreCase))
        {
            return '\t';
        }

        if (value.Equals("semicolon", StringComparison.OrdinalIgnoreCase))
        {
            return ';';
        }

        if (value.Length == 1 && value[0] is not ('\r' or '\n' or '"'))
        {
            return value[0];
        }

        throw new ReportDataSourceException($"CSV 数据源 {sourceName} 的分隔符配置无效：{value}。");
    }

    private static List<List<string>> ParseRecords(string content, char separator, CancellationToken cancellationToken)
    {
        List<List<string>> records = [];
        if (string.IsNullOrEmpty(content)) return records;

        int index = content[0] == '\uFEFF' ? 1 : 0;
        List<string> currentRow = [];
        StringBuilder field = new();
        bool inQuotes = false;
        bool fieldStarted = false;

        while (index < content.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            char ch = content[index];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (index + 1 < content.Length && content[index + 1] == '"')
                    {
                        field.Append('"');
                        index += 2;
                        continue;
                    }

                    inQuotes = false;
                    index++;
                    continue;
                }

                field.Append(ch);
                index++;
                continue;
            }

            if (ch == '"' && !fieldStarted)
            {
                inQuotes = true;
                fieldStarted = true;
                index++;
                continue;
            }

            if (ch == separator)
            {
                currentRow.Add(field.ToString());
                field.Clear();
                fieldStarted = false;
                index++;
                continue;
            }

            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && index + 1 < content.Length && content[index + 1] == '\n') index++;
                currentRow.Add(field.ToString());
                field.Clear();
                fieldStarted = false;
                if (!(currentRow.Count == 1 && currentRow[0].Length == 0))
                {
                    records.Add(currentRow);
                }

                currentRow = [];
                index++;
                continue;
            }

            field.Append(ch);
            fieldStarted = true;
            index++;
        }

        if (inQuotes)
        {
            throw new ReportDataSourceException("CSV 数据源存在未闭合的双引号字段。");
        }

        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString());
            if (!(currentRow.Count == 1 && currentRow[0].Length == 0))
            {
                records.Add(currentRow);
            }
        }

        return records;
    }

    private sealed record CsvParseOptions(char Separator, bool HasHeader, bool TrimWhitespace);
}

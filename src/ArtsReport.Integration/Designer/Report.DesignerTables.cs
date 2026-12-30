using System.Buffers;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration.Designer;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>在打开设计器时生成一次整表快照。混合来源缺少绑定时只打开模板，不发送部分业务行。</summary>
    /// <param name="document">当前模板，按数据源对象及注册时的内部名和引用名核对身份。</param>
    /// <param name="token">取消本次快照，不影响运行绑定。</param>
    /// <param name="json">Web 宿主明确授权设计器使用的 JSON 正文。</param>
    /// <param name="parameters">本次设计允许传给浏览器的标量参数。</param>
    /// <returns>仅供当前设计窗口使用的预览正文，没有完整的整表绑定时返回空。</returns>
    internal string? CreateTablePreview(ReportDocument document, CancellationToken token,
        IReadOnlyDictionary<string, string>? json = null, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        if (_registeredTables.Count == 0 && json is not { Count: > 0 } && parameters is not { Count: > 0 }) return null;
        var sources = document.DataSources.Where(source => source.Enabled).ToArray();
        if (sources.Length == 0 && parameters is not { Count: > 0 }) return null;

        // 先核对整组，再读第一行。不能从 DataView 取底表、枚举业务对象或替未注册的源访问数据库。
        foreach (var source in sources)
        {
            if (json?.ContainsKey(source.Name) == true) continue;
            if (!_registeredTables.TryGetValue(source, out var binding) ||
                source.Name != binding.Name || source.ReferenceName != binding.Reference) return null;
        }
        if (sources.Length > ReportPreviewData.MaxSources)
            throw new DesignerPreviewLimitException($"设计器预览最多支持 {ReportPreviewData.MaxSources} 张表，请提供精简样本。");

        ArrayBufferWriter<byte> buffer = new();
        using Utf8JsonWriter writer = new(buffer);
        writer.WriteStartObject();
        writer.WriteNumber("version", 1);
        writer.WriteStartObject("dataSources");
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            if (json is not null && json.TryGetValue(source.Name, out string? body))
            {
                CheckPreviewSize(writer.BytesCommitted + writer.BytesPending + body.Length);
                writer.WritePropertyName(source.Name);
                writer.WriteRawValue(body);
                CheckPreviewSize(writer.BytesCommitted + writer.BytesPending);
            }
            else
            {
                WritePreviewTable(writer, source, _registeredTables[source].Table, token);
            }
        }
        writer.WriteEndObject();
        if (parameters is { Count: > 0 })
        {
            writer.WriteStartObject("parameters");
            foreach (var (name, value) in parameters)
            {
                writer.WritePropertyName(name);
                WritePreviewValue(writer, value ?? DBNull.Value);
                CheckPreviewSize(writer.BytesCommitted + writer.BytesPending);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.Flush();
        // 最后一列之后的括号、空表及表名也计入总预算，不能等传入设计器时才报正文超限。
        CheckPreviewSize(buffer.WrittenCount);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>只发送启用字段实际引用的物理列，保留空表和当前行顺序。</summary>
    /// <param name="writer">本次窗口独有的临时预览数据写入器。</param>
    /// <param name="source">与宿主表匹配的模板源，决定内部绑定名、字段路径与类型。</param>
    /// <param name="table">当前注册的整表，按业务准备的规则排除已删除行。</param>
    /// <param name="token">取消本次窗口输入的生成。</param>
    private void WritePreviewTable(Utf8JsonWriter writer, ReportDataSource source, DataTable table, CancellationToken token)
    {
        var fields = ReportFieldBindings.Create(source, token);
        HashSet<string> names = new(fields.Direct.Keys, StringComparer.OrdinalIgnoreCase);
        names.UnionWith(fields.Paths.Select(path => path.Path));
        // 即使另一列用 Path 引用了已禁用的物理列，也不能把原值送入窗口。
        names.ExceptWith(source.Fields.Where(field => !field.Enabled).Select(field => field.Name));
        var columns = table.Columns.Cast<DataColumn>().Where(column => names.Contains(column.ColumnName)).ToArray();

        // JSON 源的查询路径会在预览时再次解析，按原路径包裹行集，其他类型的查询不会进入临时数据。
        writer.WritePropertyName(source.Name);
        string[] path = source.Kind == ReportDataSourceKind.Json && !string.IsNullOrWhiteSpace(source.Query)
            ? source.Query.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        foreach (string segment in path)
        {
            writer.WriteStartObject();
            writer.WritePropertyName(segment);
        }
        writer.WriteStartArray();
        int count = 0;
        foreach (DataRow row in table.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.RowState == DataRowState.Deleted) continue;
            if (++count > ReportPreviewData.MaxRows)
                throw new DesignerPreviewLimitException($"数据源 {source.Name} 超过设计器预览的 {ReportPreviewData.MaxRows} 行上限，请提供精简样本。");
            writer.WriteStartObject();
            foreach (DataColumn column in columns)
            {
                writer.WritePropertyName(column.ColumnName);
                WritePreviewValue(writer, ReadTableValue(source, row, column));
                CheckPreviewSize(writer.BytesCommitted + writer.BytesPending);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        foreach (string _ in path) writer.WriteEndObject();
    }

    /// <summary>判定自动快照的 UTF-8 数据预算。写入前可先按已知的长度下限排除过大的单元格。</summary>
    /// <param name="bytes">正文已用的字节数或单元格编码所需字节下限。</param>
    /// <exception cref="DesignerPreviewLimitException">整份快照无法完整传输，不能默认截断。</exception>
    private static void CheckPreviewSize(long bytes)
    {
        if (bytes > ReportPreviewData.MaxContentBytes)
            throw new DesignerPreviewLimitException("设计器预览数据超过 1 MiB，请提供精简样本。");
    }

    /// <summary>按预览协议写入已知标量。禁止反射对象成员或调用未知类型的 ToString，异常不包含业务值。</summary>
    /// <param name="writer">已写入列名的预览数据写入器。</param>
    /// <param name="value">按当前空值策略读取的单元格值。</param>
    /// <exception cref="ReportDataSourceException">类型未受支持或浮点数非有限值。</exception>
    /// <exception cref="DesignerPreviewLimitException">单元格自身已超过快照容量。</exception>
    private static void WritePreviewValue(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case DBNull: writer.WriteNullValue(); break;
            case string text: CheckPreviewSize(text.Length); writer.WriteStringValue(text); break;
            case char character: writer.WriteStringValue(character.ToString()); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case byte or sbyte or short or ushort or int or uint or long:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture)); break;
            case ulong number: writer.WriteNumberValue(number); break;
            case decimal number: writer.WriteNumberValue(number); break;
            case float number when float.IsFinite(number): writer.WriteNumberValue(number); break;
            case double number when double.IsFinite(number): writer.WriteNumberValue(number); break;
            case DateTime date: writer.WriteStringValue(date); break;
            case DateTimeOffset date: writer.WriteStringValue(date); break;
            case DateOnly date: writer.WriteStringValue(date.ToString("O", CultureInfo.InvariantCulture)); break;
            case TimeOnly time: writer.WriteStringValue(time.ToString("O", CultureInfo.InvariantCulture)); break;
            case TimeSpan span: writer.WriteStringValue(span.ToString("c", CultureInfo.InvariantCulture)); break;
            case Guid id: writer.WriteStringValue(id); break;
            case byte[] bytes: CheckPreviewSize(bytes.Length); writer.WriteBase64StringValue(bytes); break;
            default: throw new ReportDataSourceException("设计器无法预览非标量或非有限数值，请提供转换后的预览样本。");
        }
    }
}

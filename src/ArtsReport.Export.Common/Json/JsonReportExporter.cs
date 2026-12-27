using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Json;

/// <summary>导出已排版、已求值的报表数据。保留物理分页和嵌套组件边界，不保存模板、脚本或媒体资源。</summary>
public sealed class JsonReportExporter : IReportRenderer
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>获取数据导出格式，独立于设计器使用的报表模板 JSON。</summary>
    public RenderFormat Format => RenderFormat.Json;

    /// <summary>将当前用途允许的布局内容写为无 BOM 的 UTF-8 JSON，不重新执行表达式或读取外部数据。</summary>
    /// <param name="context">当前渲染请求，包括准备布局、报表标题和输出用途。</param>
    /// <param name="cancellationToken">在筛选、逐页、逐格和逐个图表点写入期间检查的取消令牌。</param>
    /// <returns>带格式标识和版本的报表数据文档，空报表返回空页面数组。</returns>
    /// <exception cref="ArgumentNullException">渲染请求为空。</exception>
    /// <exception cref="ArgumentOutOfRangeException">输出用途未定义。</exception>
    /// <exception cref="OperationCanceledException">调用方取消了本次导出，不返回部分内容。</exception>
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var layout = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken);
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer, WriterOptions);
        writer.WriteStartObject();
        writer.WriteString("format", "ArtsReport.Data");
        writer.WriteNumber("version", 1);
        writer.WriteString("title", context.Title);
        writer.WriteStartArray("pages");
        foreach (var page in layout.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteNumber("pageNumber", page.PageNumber);
            writer.WriteNumber("logicalPageNumber", page.LogicalPageNumber);
            writer.WriteStartArray("bands");
            foreach (var band in page.Bands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteStartObject();
                writer.WriteString("name", band.SourceName);
                writer.WriteString("kind", band.Kind.ToString());
                WriteComponents(writer, band.Components, cancellationToken);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new RenderResult(Format, "application/json; charset=utf-8", buffer.WrittenSpan.ToArray()));
    }

    /// <summary>按原始排版顺序输出组件，保留同名实例和空容器，禁止反射展开未知内容或外部资源。</summary>
    /// <param name="writer">当前带或父级组件的 JSON 对象写入器。</param>
    /// <param name="components">经输出用途递归筛选后的组件集合。</param>
    /// <param name="token">中断当前组件或嵌套数据的取消令牌。</param>
    private static void WriteComponents(Utf8JsonWriter writer, IReadOnlyList<LayoutComponent> components, CancellationToken token)
    {
        writer.WriteStartArray("components");
        foreach (var component in components)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteString("name", component.SourceName);
            writer.WriteString("kind", component.ComponentKind);
            switch (component.Content)
            {
                case TextLayoutContent text:
                    WriteScalar(writer, text.Text, (text.NumericValue, text.DateTimeValue, text.TimeSpanValue, text.PreserveText));
                    break;
                case RichTextLayoutContent rich:
                    WriteScalar(writer, RichTextPlainTextConverter.ToPlainText(rich));
                    break;
                case CheckBoxLayoutContent check:
                    writer.WriteString("text", check.Text);
                    writer.WriteString("valueType", "boolean");
                    writer.WriteBoolean("value", check.IsChecked);
                    break;
                case BarcodeLayoutContent barcode:
                    writer.WriteString("barcodeKind", barcode.Kind.ToString());
                    WriteScalar(writer, barcode.Value);
                    WriteDiagnostic(writer, barcode.DiagnosticMessage);
                    break;
                case ZipCodeLayoutContent zip:
                    WriteScalar(writer, zip.Text);
                    break;
                case TableLayoutContent table:
                    WriteTable(writer, table, token);
                    break;
                case ChartLayoutContent chart:
                    WriteChart(writer, chart, token);
                    break;
                case ContainerLayoutContent container:
                    WriteComponents(writer, container.Components, token);
                    break;
                case SubreportLayoutContent subreport:
                    WriteDiagnostic(writer, subreport.DiagnosticMessage);
                    WriteComponents(writer, subreport.ExpandedComponents, token);
                    break;
                case PictureLayoutContent or ShapeLayoutContent or LineLayoutContent:
                    // 装饰对象只保留身份，尤其不能把本机图片路径、下载地址或内嵌原图写入数据文件。
                    writer.WriteString("valueType", "visual");
                    break;
                default:
                    WriteDiagnostic(writer, "组件没有可导出的数据内容。");
                    break;
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>输出分页后的普通表格或交叉表。每格只写一次实际锚点，不生成覆盖格或丢弃紧随合并格的值。</summary>
    /// <param name="writer">当前表格组件的 JSON 对象写入器。</param>
    /// <param name="table">已按页面切片并确定单元格原值归属的布局。</param>
    /// <param name="token">逐行和逐格检查的取消令牌。</param>
    private static void WriteTable(Utf8JsonWriter writer, TableLayoutContent table, CancellationToken token)
    {
        writer.WriteStartArray("rows");
        foreach (var row in table.Rows)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteStartArray("cells");
            foreach (var cell in row.Cells)
            {
                token.ThrowIfCancellationRequested();
                writer.WriteStartObject();
                writer.WriteNumber("rowSpan", Math.Max(1, cell.RowSpan));
                writer.WriteNumber("columnSpan", Math.Max(1, cell.ColumnSpan));
                WriteScalar(writer, cell.Text, (cell.NumericValue, cell.DateTimeValue, cell.TimeSpanValue, cell.PreserveText));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>同时保留显示文本和已确认的类型值。保留文本的片段或无原值的字符串不推断为数值、布尔或公式。</summary>
    /// <param name="writer">文本组件或单元格对象写入器。</param>
    /// <param name="text">布局呈现的原始显示文字。</param>
    /// <param name="typed">布局保存的有限数字、日期钟表值、累计时长及文本优先标记。</param>
    private static void WriteScalar(Utf8JsonWriter writer, string text,
        (double? Number, DateTime? Date, TimeSpan? Duration, bool Preserve) typed = default)
    {
        writer.WriteString("text", text);
        if (!typed.Preserve && typed.Number is double number)
        {
            writer.WriteString("valueType", "number");
            WriteNumber(writer, number);
        }
        else if (!typed.Preserve && typed.Date is DateTime date)
        {
            // 布局只保留原时钟分量，不能在导出机器上补时区或把日期换算成 UTC。
            writer.WriteString("valueType", "dateTime");
            writer.WriteString("value", DateTime.SpecifyKind(date, DateTimeKind.Unspecified));
        }
        else if (!typed.Preserve && typed.Duration is TimeSpan duration)
        {
            writer.WriteString("valueType", "duration");
            writer.WriteString("value", duration.ToString("c", CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteString("valueType", "string");
            writer.WriteString("value", text);
        }
    }

    /// <summary>按系列写入图表分类与数据点。旧布局只有 Points 时包装单系列，已有系列时忽略首系列兼容副本。</summary>
    /// <param name="writer">图表组件对象写入器。</param>
    /// <param name="chart">完成数据绑定后的图表结果。</param>
    /// <param name="token">逐系列和逐数据点检查的取消令牌。</param>
    private static void WriteChart(Utf8JsonWriter writer, ChartLayoutContent chart, CancellationToken token)
    {
        writer.WriteString("title", chart.Title);
        WriteDiagnostic(writer, chart.DiagnosticMessage);
        writer.WriteStartArray("series");
        IReadOnlyList<ChartLayoutSeries> series = chart.Series.Count == 0 && chart.Points.Count > 0
            ? [new ChartLayoutSeries { Points = chart.Points }] : chart.Series;
        foreach (var item in series)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            writer.WriteString("name", item.Name);
            writer.WriteString("kind", (item.Kind ?? chart.Kind).ToString());
            writer.WriteStartArray("points");
            foreach (var point in item.Points)
            {
                token.ThrowIfCancellationRequested();
                writer.WriteStartObject();
                writer.WriteString("category", point.Category);
                WriteNumber(writer, point.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    /// <summary>只写标准 JSON 允许的数值，非有限数用空值和诊断保留位置，不能伪造为零。</summary>
    /// <param name="writer">已打开的组件、单元格或图表数据点对象。</param>
    /// <param name="value">布局数值，不按显示文本重新解析。</param>
    private static void WriteNumber(Utf8JsonWriter writer, double value)
    {
        if (double.IsFinite(value)) writer.WriteNumber("value", value);
        else
        {
            writer.WriteNull("value");
            WriteDiagnostic(writer, "数值不是有限数，已输出 null。");
        }
    }

    /// <summary>仅给实际包含诊断的节点附加说明，便于区分空结果与无法提取数据的组件。</summary>
    /// <param name="writer">当前节点对象的 JSON 写入器。</param>
    /// <param name="message">布局层已有提示或当前导出器提供的降级原因，空白时省略。</param>
    private static void WriteDiagnostic(Utf8JsonWriter writer, string? message)
    {
        if (!string.IsNullOrWhiteSpace(message)) writer.WriteString("diagnostic", message);
    }
}

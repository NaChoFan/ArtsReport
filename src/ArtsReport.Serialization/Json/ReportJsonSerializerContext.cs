using System.Text.Json.Serialization;
using ArtsReport.Core;

namespace ArtsReport.Serialization;

/// <summary>
/// 提供报表 JSON 模板在 Native AOT 场景下使用的源生成序列化元数据。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ReportDocument))]
[JsonSerializable(typeof(ReportPage))]
[JsonSerializable(typeof(ReportBand))]
[JsonSerializable(typeof(ReportComponent))]
[JsonSerializable(typeof(TextObject))]
[JsonSerializable(typeof(CellularTextObject))]
[JsonSerializable(typeof(ZipCodeObject))]
[JsonSerializable(typeof(PictureObject))]
[JsonSerializable(typeof(TableObject))]
[JsonSerializable(typeof(TableColumn))]
[JsonSerializable(typeof(BarcodeObject))]
[JsonSerializable(typeof(MapObject))]
[JsonSerializable(typeof(DigitalSignatureObject))]
[JsonSerializable(typeof(ChartObject))]
[JsonSerializable(typeof(MatrixObject))]
[JsonSerializable(typeof(MatrixColumnSize))]
[JsonSerializable(typeof(MatrixColumnSizeTemplate))]
[JsonSerializable(typeof(MatrixAppearanceTemplate))]
[JsonSerializable(typeof(MatrixRowAppearance))]
[JsonSerializable(typeof(ReportNumberFormat))]
[JsonSerializable(typeof(ReportValueFormat))]
[JsonSerializable(typeof(ReportExpressionFormat))]
[JsonSerializable(typeof(ReportConditionalFormat))]
[JsonSerializable(typeof(SubreportObject))]
[JsonSerializable(typeof(GaugeObject))]
[JsonSerializable(typeof(RFIDLabel))]
[JsonSerializable(typeof(RfidBank))]
[JsonSerializable(typeof(ShapeObject))]
[JsonSerializable(typeof(LineObject))]
[JsonSerializable(typeof(CheckBoxObject))]
[JsonSerializable(typeof(RichTextObject))]
[JsonSerializable(typeof(ContainerObject))]
[JsonSerializable(typeof(TableRow))]
[JsonSerializable(typeof(TableCell))]
[JsonSerializable(typeof(TableCoveredCell))]
[JsonSerializable(typeof(ReportBorderSide))]
[JsonSerializable(typeof(ReportBorderSides))]
[JsonSerializable(typeof(ReportScriptEventBinding))]
[JsonSerializable(typeof(PageSettings))]
[JsonSerializable(typeof(ReportParameter))]
[JsonSerializable(typeof(ReportParameterValue))]
[JsonSerializable(typeof(ReportDataSource))]
[JsonSerializable(typeof(ReportDataField))]
[JsonSerializable(typeof(ReportDataTable))]
[JsonSerializable(typeof(ReportDataRow))]
[JsonSerializable(typeof(ReportStyle))]
internal sealed partial class ReportJsonSerializerContext : JsonSerializerContext
{
}

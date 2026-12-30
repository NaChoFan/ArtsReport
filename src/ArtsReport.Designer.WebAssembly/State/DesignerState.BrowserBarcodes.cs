using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>画布和预览共用本地码制白名单，静态图包含显示文字，旋转由外框负责。</summary>
    /// <param name="barcode">提供码制及设计框，不修改模板内容。</param>
    /// <param name="value">画布静态值或本行运行时表达式结果。</param>
    /// <returns>成功时为 PNG 数据地址。其他码制沿用内置编码器。</returns>
    internal string? EncodeBrowserBarcode(BarcodeObject barcode, string value)
    {
        if (_browserRuntime is not IJSInProcessRuntime local || value.Length is 0 or > 4096) return null;
        if (barcode.Kind is not (BarcodeKind.Industrial2Of5 or BarcodeKind.Matrix2Of5
            or BarcodeKind.DeutscheIdentcode or BarcodeKind.DeutscheLeitcode or BarcodeKind.Msi
            or BarcodeKind.Plessey or BarcodeKind.PostNet or BarcodeKind.UspsIntelligentMail
            or BarcodeKind.JapanPost or BarcodeKind.MaxiCode or BarcodeKind.Aztec
            or BarcodeKind.Code39Extended or BarcodeKind.Code93Extended or BarcodeKind.Itf14
            or BarcodeKind.Gs1DataBar or BarcodeKind.Gs1DataBarStacked or BarcodeKind.Gs1DataBarLimited
            or BarcodeKind.Gs1DataBarStackedOmnidirectional or BarcodeKind.Code128)) return null;
        bool sideways = barcode.Angle % 180 is 90 or -90;
        try
        {
            return local.Invoke<string>("artsReportBarcode.render",
                FrxReportTemplateSerializer.MapBarcodeName(barcode.Kind), value, barcode.ShowText,
                sideways ? barcode.Height : barcode.Width, sideways ? barcode.Width : barcode.Height);
        }
        catch (JSException)
        {
            // 继续显示对应码制的模块或诊断，不能拿其他编码代替空结果。
            return null;
        }
    }
}

using System.Xml.Serialization;

namespace ArtsReport.Core;

/// <summary>
/// 表示可包含其他报表组件的容器；子组件坐标相对于容器左上角。
/// </summary>
public sealed class ContainerObject : ReportComponent
{
    /// <summary>
    /// 获取或设置容器中的子组件集合；集合顺序同时表示绘制层级。
    /// </summary>
    [XmlArrayItem("TextObject", typeof(TextObject))]
    [XmlArrayItem("ZipCodeObject", typeof(ZipCodeObject))]
    [XmlArrayItem("PictureObject", typeof(PictureObject))]
    [XmlArrayItem("TableObject", typeof(TableObject))]
    [XmlArrayItem("MatrixObject", typeof(MatrixObject))]
    [XmlArrayItem("BarcodeObject", typeof(BarcodeObject))]
    [XmlArrayItem("MapObject", typeof(MapObject))]
    [XmlArrayItem("DigitalSignatureObject", typeof(DigitalSignatureObject))]
    [XmlArrayItem("ChartObject", typeof(ChartObject))]
    [XmlArrayItem("SubreportObject", typeof(SubreportObject))]
    [XmlArrayItem("GaugeObject", typeof(GaugeObject))]
    [XmlArrayItem("RFIDLabel", typeof(RFIDLabel))]
    [XmlArrayItem("ShapeObject", typeof(ShapeObject))]
    [XmlArrayItem("LineObject", typeof(LineObject))]
    [XmlArrayItem("CheckBoxObject", typeof(CheckBoxObject))]
    [XmlArrayItem("RichTextObject", typeof(RichTextObject))]
    [XmlArrayItem("ContainerObject", typeof(ContainerObject))]
    public List<ReportComponent> Components { get; set; } = [];
}

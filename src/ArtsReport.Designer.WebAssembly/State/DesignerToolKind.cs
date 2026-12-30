namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>
/// 标识可从设计器工具箱拖入画布的组件类型。
/// </summary>
public enum DesignerToolKind
{
    /// <summary>文本组件。</summary>
    Text,
    /// <summary>逐字符分格文本组件。</summary>
    CellularText,
    /// <summary>FastReport 兼容邮编分段组件。</summary>
    ZipCode,
    /// <summary>图片组件。</summary>
    Picture,
    /// <summary>表格组件。</summary>
    Table,
    /// <summary>条码组件。</summary>
    Barcode,
    /// <summary>图表组件。</summary>
    Chart,
    /// <summary>交叉表组件。</summary>
    Matrix,
    /// <summary>形状组件。</summary>
    Shape,
    /// <summary>直线组件。</summary>
    Line,
    /// <summary>复选框组件。</summary>
    CheckBox,
    /// <summary>富文本组件。</summary>
    RichText,
    /// <summary>子报表组件。</summary>
    Subreport,
    /// <summary>可包含其他组件的容器。</summary>
    Container,
    /// <summary>带数值表达式的半圆、直线或进度仪表。</summary>
    Gauge,
    /// <summary>本地图层及报表数据点。</summary>
    Map,
    /// <summary>用于独立物理标签的 EPC 与用户区数据定义。</summary>
    Rfid,
    /// <summary>可在导出 PDF 后签署的空白签名域。</summary>
    DigitalSignature,
    /// <summary>紧凑的单系列折线图，可按数据带当前行筛选明细。</summary>
    Sparkline,
}

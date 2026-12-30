namespace ArtsReport.Core;

/// <summary>
/// 定义设计器第一版支持维护的条码类型。
/// </summary>
public enum BarcodeKind
{
    /// <summary>
    /// Code 128 一维条码。
    /// </summary>
    Code128,

    /// <summary>
    /// Code 39 一维条码。
    /// </summary>
    Code39,

    /// <summary>
    /// EAN-13 商品条码。
    /// </summary>
    Ean13,

    /// <summary>
    /// QR Code 二维码。
    /// </summary>
    QrCode,

    /// <summary>EAN-8 商品条码（7 或 8 位数字）。</summary>
    Ean8 = 4,

    /// <summary>UPC-A 北美商品条码（11 或 12 位数字）。</summary>
    UpcA = 5,

    /// <summary>交叉 25 码（Interleaved 2 of 5，偶数位数字）。</summary>
    Interleaved2Of5 = 6,

    /// <summary>Codabar 库德巴码（医疗与物流高频一维条码）。</summary>
    Codabar = 7,

    /// <summary>Code 93 高密度一维条码（双校验位）。</summary>
    Code93 = 8,

    /// <summary>UPC-E0 零压缩商品码，采用号码系统 0，接受六位正文或含前缀的七位、八位值。</summary>
    UpcE0 = 9,

    /// <summary>UPC-E1 零压缩商品码，采用号码系统 1，接受六位正文或含前缀的七位、八位值。</summary>
    UpcE1 = 10,

    /// <summary>供商品主码旁独立排版的两位期刊附加码。</summary>
    Supplement2 = 11,

    /// <summary>供商品主码旁独立排版的五位价格附加码。</summary>
    Supplement5 = 12,

    /// <summary>ITF-14 物流包装码，接受十三位正文或带校验位的十四位 GTIN。</summary>
    Itf14 = 13,

    /// <summary>单轨 Pharmacode 药品包装码，接受 3 到 131070 的十进制整数。</summary>
    Pharmacode = 14,

    /// <summary>GS1-128 物流码，接受括号式应用标识符序列，含分隔符最多 48 个数据字符。</summary>
    Gs1Code128 = 15,

    /// <summary>Data Matrix ECC 200 方形码，自动选择符号尺寸，支持 ASCII 及连续十进制数字压缩。</summary>
    DataMatrix = 16,

    /// <summary>GS1 DataMatrix ECC 200，使用括号形式的应用标识符，首个及间隔 FNC1 由编码器写入。</summary>
    Gs1DataMatrix = 17,

    /// <summary>GS1 DataBar Omnidirectional，全向商品码，支持 GTIN-14。</summary>
    Gs1DataBar = 18,

    /// <summary>标准 PDF417 多行条码，支持 ASCII 及带 ECI 的 UTF-8。</summary>
    Pdf417 = 19,

    /// <summary>GS1 DataBar Expanded，使用括号式应用标识符，可在商品号后继续编码批次、日期等字段。</summary>
    Gs1DataBarExpanded = 20,

    /// <summary>GS1 DataBar Expanded Stacked，按字符对分行的扩展堆叠码。</summary>
    Gs1DataBarExpandedStacked = 21,

    /// <summary>GS1 DataBar Stacked，使用 5 和 7 个模块高的上下两行编码 GTIN-14。</summary>
    Gs1DataBarStacked = 22,

    /// <summary>GS1 DataBar Stacked Omnidirectional，使用两行及三层分隔图案的全向商品码。</summary>
    Gs1DataBarStackedOmnidirectional = 23,

    /// <summary>GS1 DataBar Limited，适用于首位为 0 或 1 的 GTIN-14。</summary>
    Gs1DataBarLimited = 24,

    /// <summary>GS1 DataBar Truncated，采用与全向码相同的商品号和条空图案，按 96 × 13 模块固定长宽比。</summary>
    Gs1DataBarTruncated = 25,

    /// <summary>工业二五码。</summary>
    Industrial2Of5 = 26,

    /// <summary>矩阵二五码。</summary>
    Matrix2Of5 = 27,

    /// <summary>德国邮政 Identcode。</summary>
    DeutscheIdentcode = 28,

    /// <summary>德国邮政 Leitcode。</summary>
    DeutscheLeitcode = 29,

    /// <summary>MSI 库存码。</summary>
    Msi = 30,

    /// <summary>Plessey 条码。</summary>
    Plessey = 31,

    /// <summary>美国邮政 PostNet。</summary>
    PostNet = 32,

    /// <summary>美国邮政 Intelligent Mail。</summary>
    UspsIntelligentMail = 33,

    /// <summary>日本邮政四态码。</summary>
    JapanPost = 34,

    /// <summary>MaxiCode 二维码。</summary>
    MaxiCode = 35,

    /// <summary>Aztec 二维码。</summary>
    Aztec = 36,

    /// <summary>全 ASCII Code 39。</summary>
    Code39Extended = 37,

    /// <summary>全 ASCII Code 93。</summary>
    Code93Extended = 38,
}

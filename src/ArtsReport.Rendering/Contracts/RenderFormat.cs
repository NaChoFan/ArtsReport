namespace ArtsReport.Rendering;

/// <summary>
/// 定义报表渲染输出格式。
/// </summary>
public enum RenderFormat
{
    /// <summary>
    /// HTML 输出格式。
    /// </summary>
    Html,

    /// <summary>
    /// PDF 输出格式。
    /// </summary>
    Pdf,

    /// <summary>
    /// Excel Open XML 工作簿输出格式。
    /// </summary>
    Xlsx,

    /// <summary>Word Open XML 文档输出格式。</summary>
    Docx,

    /// <summary>逗号分隔数据输出格式。</summary>
    Csv,

    /// <summary>可缩放矢量图输出格式。</summary>
    Svg,

    /// <summary>PNG 位图输出格式。</summary>
    Png,

    /// <summary>OpenDocument Spreadsheet原生工作簿；追加编号，保留已发布格式的整数值。</summary>
    Ods = 7,

    /// <summary>RTF 富文本文档输出格式。</summary>
    Rtf = 8,

    /// <summary>OpenDocument Text (ODF 1.3) 原生文字文档输出格式。</summary>
    Odt = 9,

    /// <summary>SpreadsheetML 报表 XML 表格输出格式（对标 FastReport 2027.1 报表 XML 导出，区别于模板 XML）。</summary>
    Xml = 10,

    /// <summary>按准备页、报表带和组件导出已求值的 JSON 数据，与模板 JSON 分开。</summary>
    Json = 11,

    /// <summary>采用 JPEG 有损压缩的连续页面图像。</summary>
    Jpeg = 12,

    /// <summary>采用 WebP 编码的连续页面图像。</summary>
    WebP = 13,

    /// <summary>未压缩的 24 位 Windows 位图，按行从底部向上存储。</summary>
    Bmp = 14,

    /// <summary>未压缩的多页 TIFF 位图，每个图像目录对应一张物理纸张。</summary>
    Tiff = 15,

    /// <summary>PowerPoint Open XML 演示文稿，每张物理纸对应一张幻灯片。</summary>
    Pptx = 16,

    /// <summary>OpenDocument 演示文稿，按原始页序生成幻灯片。</summary>
    Odp = 17,

    /// <summary>以固定纸张尺寸保存的 XPS 文档。</summary>
    Xps = 18,

    /// <summary>多页 PostScript 文件，使用 RGB 纸面图像。</summary>
    Ps = 19,

    /// <summary>可用 XeLaTeX 处理的正文与表格数据源文件。</summary>
    Tex = 20,

    /// <summary>dBASE III 字符字段表，以 UTF-8 保存排版后的数据。</summary>
    Dbf = 21,

    /// <summary>可由 WPF 读取的独立 FixedDocument，使用路径描绘纸面。</summary>
    Xaml = 22,

    /// <summary>将内嵌资源的 HTML 报表封装为单个 MHTML 归档文件。</summary>
    Mht = 23,

    /// <summary>单张索引色 GIF 图像，全部纸张按页序纵向排列。</summary>
    Gif = 24,

    /// <summary>Windows 增强型图元文件，在同一画布中纵向排列各页。</summary>
    Emf = 25,

    /// <summary>按纸张尺寸生成的单色 Zebra 打印机指令文件，不直接发送打印任务。</summary>
    Zpl = 26,

    /// <summary>UTF-8 纯文本文件，表格用制表符分列，物理页用换页符分开。</summary>
    Txt = 27,

    /// <summary>在 PPML 2.1 文档中嵌入物理页的印刷内容。</summary>
    Ppml = 28,

    /// <summary>按毫米生成的 DXF 模型空间图形，每张纸使用单独的图层。</summary>
    Dxf = 29,

    /// <summary>使用实心填充矩形的 HP-GL/2 单色绘图文件。</summary>
    Hpgl = 30,
}

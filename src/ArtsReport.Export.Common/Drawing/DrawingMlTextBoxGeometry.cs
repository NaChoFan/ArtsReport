using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Export.Common;

/// <summary>提供 Word 与 Excel 共用的 DrawingML 文本框几何，保留可编辑文本与选择性边框。</summary>
public static class DrawingMlTextBoxGeometry
{
    /// <summary>将普通报表边框像素宽度转换为DrawingML EMU并限制到合法线宽范围，不用于专用磅笔画。</summary>
    /// <param name="pixelWidth">普通边框像素宽度。</param>
    /// <returns>介于1和20116800之间的DrawingML线宽。</returns>
    public static long GetBorderWidth(double pixelWidth) =>
        (long)Math.Clamp(Math.Round(ReportBorderWidthConverter.ToPoints(pixelWidth) * 12700), 1, 20116800);

    /// <summary>创建矩形或部分边框自定义几何；背景独立填充，边线不闭合，未知边框标志忽略。</summary>
    /// <param name="borders">需要描边的矩形边。</param>
    /// <returns>独立的 DrawingML 几何节点，调用方负责填充色和线条样式。</returns>
    public static XElement Create(ReportBorderLines borders)
    {
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        borders &= ReportBorderLines.All;
        if (borders is ReportBorderLines.None or ReportBorderLines.All)
            return new(a + "prstGeom", new XAttribute("prst", "rect"), new XElement(a + "avLst"));

        // 归一化坐标让背景、边线与文本框同步缩放；背景路径禁止描边。
        const int extent = 100000;
        XElement paths = new(a + "pathLst", new XElement(a + "path",
            new XAttribute("w", extent), new XAttribute("h", extent), new XAttribute("stroke", 0),
            new XAttribute("fill", "norm"), Point("moveTo", 0, 0), Point("lnTo", extent, 0),
            Point("lnTo", extent, extent), Point("lnTo", 0, extent), new XElement(a + "close")));
        AddEdge(ReportBorderLines.Left, 0, 0, 0, extent);
        AddEdge(ReportBorderLines.Top, 0, 0, extent, 0);
        AddEdge(ReportBorderLines.Right, extent, 0, extent, extent);
        AddEdge(ReportBorderLines.Bottom, 0, extent, extent, extent);
        return new(a + "custGeom", new XElement(a + "avLst"), new XElement(a + "gdLst"),
            new XElement(a + "ahLst"), new XElement(a + "cxnLst"),
            new XElement(a + "rect", new XAttribute("l", 0), new XAttribute("t", 0), new XAttribute("r", "w"), new XAttribute("b", "h")), paths);

        XElement Point(string command, int x, int y) => new(a + command,
            new XElement(a + "pt", new XAttribute("x", x), new XAttribute("y", y)));

        void AddEdge(ReportBorderLines edge, int x1, int y1, int x2, int y2)
        {
            if ((borders & edge) == 0) return;
            paths.Add(new XElement(a + "path", new XAttribute("w", extent), new XAttribute("h", extent),
                new XAttribute("fill", "none"), new XAttribute("stroke", 1), Point("moveTo", x1, y1), Point("lnTo", x2, y2)));
        }
    }
}

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ArtsReport.Export.Pdf")]
[assembly: InternalsVisibleTo("ArtsReport.Printing.Platform")]
[assembly: InternalsVisibleTo("ArtsReport.Wpf")]
[assembly: InternalsVisibleTo("ArtsReport.Tests")]
// ODS沿既有PDF机制复用确定条码几何，避免新增永久公开API或复制模块宽度/说明区算法。
[assembly: InternalsVisibleTo("ArtsReport.Export.Excel")]
// Word 与工作簿、演示文档共用相同的可编辑 DrawingML 路径。
[assembly: InternalsVisibleTo("ArtsReport.Export.Word")]
// WASM 使用 Canvas 获取像素，仍共用同一份像素预算和 BMP 编码。
[assembly: InternalsVisibleTo("ArtsReport.Designer.WebAssembly")]

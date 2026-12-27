using System.Runtime.CompilerServices;

// SVG导出与HTML预览共享内部颜色边界，避免复制规则或新增永久公共API。
[assembly: InternalsVisibleTo("ArtsReport.Export.Common")]
// 画布直接复用 HTML 表格的合并占位和矢量边框，避免按 CSS 虚线近似不同线型。
[assembly: InternalsVisibleTo("ArtsReport.Designer.WebAssembly")]
// PDF 的外部链接遵守网页预览相同的协议限制。
[assembly: InternalsVisibleTo("ArtsReport.Export.Pdf")]
// 云盘上传仅允许离线测试替换处理器，避免对外开放可自动跳转的请求入口。
[assembly: InternalsVisibleTo("ArtsReport.Tests")]

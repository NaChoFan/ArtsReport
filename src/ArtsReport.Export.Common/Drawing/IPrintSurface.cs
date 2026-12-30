using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>打印设备的绘图指令。原点在纸张左上，向下为正，每英寸 72 磅。路径和原图只在调用期间有效。</summary>
internal interface IPrintSurface
{
    /// <summary>保存当前变换和裁剪。</summary>
    void Save();
    /// <summary>恢复最近一次保存的绘图状态。</summary>
    void Restore();
    /// <summary>按当前坐标系平移。</summary>
    void Translate(float x, float y);
    /// <summary>按当前原点缩放。</summary>
    void Scale(float x, float y);
    /// <summary>按当前原点顺时针旋转。</summary>
    void Rotate(float degrees);
    /// <summary>将可见区域与给定路径相交。</summary>
    void Clip(SKPath path);
    /// <summary>填充几何图形，包括字形、描边和条码模块。</summary>
    void Fill(SKPath path, SKColor color);
    /// <summary>绘制报表中的原始图片或图片水印。</summary>
    void DrawImage(SKImage image, SKRect bounds, byte opacity);
}

using System.Buffers.Binary;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>把已有 DIB 封装成标准 EMF，连续画布使用一条 EMR_STRETCHDIBITS，无平台图形句柄。</summary>
internal static class EnhancedMetafile
{
    /// <summary>写入 108 字节增强头、DIB 绘制记录与结束记录，源位图使用自下而上的 24 位颜色。</summary>
    /// <param name="bmp">由共享编码器生成的完整 BMP 文件。</param>
    /// <param name="token">开始封装及复制完成时检查取消。</param>
    /// <returns>96 DPI 的 EMF 文件，使用 0.01 毫米框架坐标。</returns>
    internal static byte[] Write(byte[] bmp, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int width = BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(18));
        int height = BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(22));
        if (width > 8_000_000 || height > 8_000_000) throw new ReportRenderingException("EMF 的物理尺寸超出坐标范围。");
        int pixelBytes = bmp.Length - 54;
        const int header = 108, descriptor = 80, info = 40, end = 20;
        var bytes = new byte[header + descriptor + info + pixelBytes + end];
        using var stream = new MemoryStream(bytes, writable: true);
        using var w = new BinaryWriter(stream);
        w.Write(1); w.Write(header);
        w.Write(0); w.Write(0); w.Write(width - 1); w.Write(height - 1);
        w.Write(0); w.Write(0); w.Write((int)Math.Round(width * 2540d / 96)); w.Write((int)Math.Round(height * 2540d / 96));
        w.Write(0x464D4520); w.Write(0x00010000); w.Write(bytes.Length); w.Write(3);
        w.Write(1); // 一个保留句柄和零填充。
        stream.Position = 72;
        // 虚拟参考设备为十英寸见方，使像素和毫米均为精确整数。
        w.Write(960); w.Write(960); w.Write(254); w.Write(254);
        stream.Position = 100;
        w.Write(254000); w.Write(254000);
        w.Write(81); w.Write(descriptor + info + pixelBytes);
        w.Write(0); w.Write(0); w.Write(width - 1); w.Write(height - 1);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(width); w.Write(height);
        w.Write(descriptor); w.Write(info); w.Write(descriptor + info); w.Write(pixelBytes);
        w.Write(0); w.Write(0x00CC0020); w.Write(width); w.Write(height);
        w.Write(bmp.AsSpan(14));
        w.Write(14); w.Write(end); w.Write(0); w.Write(16); w.Write(end);
        token.ThrowIfCancellationRequested();
        return bytes;
    }
}

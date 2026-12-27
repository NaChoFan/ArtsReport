using System.Buffers.Binary;
using System.IO.Compression;
using ArtsReport.Core;
using ArtsReport.Export.Common.Images;
using ArtsReport.Layout;

namespace ArtsReport.Export.Common;

/// <summary>把布局层条码模块编码为无需图形库的标准灰度 PNG，供 XLSX 与 DOCX Drawing 原生嵌入。</summary>
public static class BarcodePngEncoder
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>尝试编码一维或二维条码；模块为空或尺寸不一致时返回失败。</summary>
    public static bool TryEncode(BarcodeLayoutContent barcode, out byte[] content)
    {
        ArgumentNullException.ThrowIfNull(barcode);
        content = [];
        if (barcode.Modules.Count == 0) return false;
        int matrixSize = barcode.MatrixSize;
        bool isMatrix = matrixSize > 0;
        if (matrixSize < 0 || isMatrix && !BarcodeModuleMetrics.IsValidMatrix(barcode.Kind, matrixSize, barcode.Modules.Count)) return false;
        double totalWidth;
        try { totalWidth = BarcodeModuleMetrics.GetTotalWidth(barcode); } catch (InvalidDataException) { return false; }
        int quietModules = isMatrix ? 4 : 10;
        // 密集 Data Matrix 在每模块两像素时可能漏检边缘时钟轨，嵌入图片至少保留四像素。
        int minimumScale = barcode.Kind is BarcodeKind.DataMatrix or BarcodeKind.Gs1DataMatrix ? 4 : 2;
        int scale = isMatrix ? Math.Clamp(240 / Math.Max(1, matrixSize + quietModules * 2), minimumScale, 8) : (int)Math.Clamp(600 / Math.Max(1, totalWidth + quietModules * 2), 1, 4);
        int moduleWidth = isMatrix ? matrixSize : barcode.Modules.Count;
        int moduleHeight = isMatrix ? barcode.MatrixRows : 40;
        double physicalWidth = ((isMatrix ? matrixSize : totalWidth) + quietModules * 2) * scale;
        if (physicalWidth > int.MaxValue) return false;
        int width = (int)Math.Ceiling(physicalWidth);
        int height = (moduleHeight + quietModules * 2) * scale;
        if (((long)width + 1) * height > 120_000_000) return false;
        byte[] pixels = new byte[(width + 1) * height];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < height; y++) pixels[y * (width + 1)] = 0;
        for (int moduleY = 0; moduleY < moduleHeight; moduleY++)
        {
            double position = 0;
            for (int moduleX = 0; moduleX < moduleWidth; moduleX++)
            {
                double weight = isMatrix ? 1 : BarcodeModuleMetrics.GetWidth(barcode, moduleX), left = position; position += weight;
                bool dark = isMatrix ? barcode.Modules[moduleY * matrixSize + moduleX] : barcode.Modules[moduleX];
                if (!dark) continue;
                int startX = (int)Math.Round((quietModules + left) * scale);
                int endX = (int)Math.Round((quietModules + position) * scale);
                int startY = (quietModules + moduleY) * scale;
                for (int pixelY = startY; pixelY < startY + scale; pixelY++)
                {
                    int rowOffset = pixelY * (width + 1) + 1;
                    Array.Fill(pixels, (byte)0, rowOffset + startX, endX - startX);
                }
            }
        }
        using MemoryStream output = new();
        output.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(4, 4), height);
        header[8] = 8; header[9] = 0; header[10] = 0; header[11] = 0; header[12] = 0;
        PngChunkWriter.Write(output, "IHDR", header);
        using MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(pixels);
        PngChunkWriter.Write(output, "IDAT", compressed.ToArray());
        PngChunkWriter.Write(output, "IEND", ReadOnlySpan<byte>.Empty);
        content = output.ToArray();
        return true;
    }
}

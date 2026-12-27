using System.Buffers.Binary;
using ArtsReport.Export.Common.Images;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Output;

/// <summary>直接按 TIFF 标签读取目录和条带，覆盖跨页长宽变化、两种输入顺序、复用取行缓冲区及失败边界。</summary>
public sealed class TiffImageEncoderTests
{
    /// <summary>第一张纸宽一像素、三行共九字节，目录须对齐而行不能补齐，第二张纸须从自己的第一行读取。</summary>
    /// <param name="rgba">浏览器为 RGBA，本机位图为 BGRA，编码后应为同一组 RGB。</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DifferentPageSizesUseIndependentDirectoriesAndTightlyPackedRows(bool rgba)
    {
        var requests = new List<int>();
        var row = new byte[8];
        byte[] file = TiffImageEncoder.Encode(
        [
            (1, 3, y =>
            {
                requests.Add(y);
                row[rgba ? 0 : 2] = (byte)(y + 1);
                row[1] = 21;
                row[rgba ? 2 : 0] = 99;
                row[3] = 255;
                return row;
            }),
            (2, 1, y =>
            {
                requests.Add(y);
                return rgba ? new byte[] { 7, 8, 9, 255, 11, 12, 13, 255 } : new byte[] { 9, 8, 7, 255, 13, 12, 11, 255 };
            }),
        ], rgba, default);

        Assert.Equal(new[] { 0, 1, 2, 0 }, requests);
        Assert.True(file.AsSpan().StartsWith("II*\0"u8));
        int first = ReadInt(file, 4);
        var tags = ReadDirectory(file, first, out int second);
        Assert.Equal(1, tags[256]);
        Assert.Equal(3, tags[257]);
        Assert.Equal(1, tags[259]);
        Assert.Equal(2, tags[262]);
        Assert.Equal(3, tags[277]);
        Assert.Equal(3, tags[278]);
        Assert.Equal(9, tags[279]);
        Assert.Equal(2, tags[296]);
        Assert.Equal(2 << 16, tags[297]);
        Assert.Equal(new byte[] { 8, 0, 8, 0, 8, 0 }, file.AsSpan(tags[258], 6).ToArray());
        foreach (int tag in new[] { 282, 283 })
        {
            Assert.Equal(96, ReadInt(file, tags[tag]));
            Assert.Equal(1, ReadInt(file, tags[tag] + 4));
        }
        Assert.Equal(new byte[] { 1, 21, 99, 2, 21, 99, 3, 21, 99 }, file.AsSpan(tags[273], tags[279]).ToArray());
        Assert.True(second >= tags[273] + tags[279] && second % 2 == 0);
        tags = ReadDirectory(file, second, out int end);
        Assert.Equal(0, end);
        Assert.Equal(2, tags[256]);
        Assert.Equal(1, tags[257]);
        Assert.Equal(6, tags[279]);
        Assert.Equal((2 << 16) | 1, tags[297]);
        Assert.Equal(new byte[] { 7, 8, 9, 11, 12, 13 }, file.AsSpan(tags[273], tags[279]).ToArray());
    }

    /// <summary>尾页不合法时不能开始取首页像素，也不能把极大尺寸的乘积按整数溢出后的值分配。</summary>
    /// <param name="width">尾页声明的像素宽度。</param>
    /// <param name="height">尾页声明的像素高度。</param>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(2, -1)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(12000, 10000)]
    public void ValidatesTotalBudgetAndAllDimensionsBeforeReading(int width, int height)
    {
        int calls = 0;
        Func<int, ReadOnlyMemory<byte>> readRow = _ => { calls++; return new byte[4]; };
        Assert.Throws<ReportRenderingException>(() => TiffImageEncoder.Encode([(1, 1, readRow), (width, height, readRow)], true, default));
        Assert.Equal(0, calls);
    }

    /// <summary>空文档、空委托和像素不足分别报告渲染错误，避免生成无法解码的部分文件。</summary>
    [Fact]
    public void RejectsMissingPagesAndTruncatedRows()
    {
        Assert.Throws<ReportRenderingException>(() => TiffImageEncoder.Encode([], false, default));
        Assert.Throws<ReportRenderingException>(() => TiffImageEncoder.Encode([(1, 1, null!)], false, default));
        Assert.Throws<ReportRenderingException>(() => TiffImageEncoder.Encode([(2, 1, _ => new byte[7])], false, default));
    }

    /// <summary>预取消不读取任何像素，最后一行的回调触发取消时仍应放弃整个结果。</summary>
    [Fact]
    public void CancellationDuringLastReadPreventsPublication()
    {
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        Func<int, ReadOnlyMemory<byte>> read = _ => { calls++; cancellation.Cancel(); return new byte[4]; };
        Assert.Throws<OperationCanceledException>(() => TiffImageEncoder.Encode([(1, 1, read)], true, cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => TiffImageEncoder.Encode([(1, 1, read)], true, cancellation.Token));
        Assert.Equal(1, calls);
    }

    /// <summary>按文件声明的项目数量定位下一页，验证标签顺序、位深数组和页码的 SHORT 类型与数量。</summary>
    /// <param name="file">完整 TIFF 字节。</param>
    /// <param name="offset">文件头或上一目录给出的偏移。</param>
    /// <param name="next">下一图像目录位置，末页应为零。</param>
    /// <returns>标签编号到内联数据或数据位置的映射。</returns>
    private static Dictionary<int, int> ReadDirectory(byte[] file, int offset, out int next)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));
        var tags = new Dictionary<int, int>();
        int previous = 0;
        offset += 2;
        for (int i = 0; i < count; i++, offset += 12)
        {
            int tag = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset));
            Assert.True(previous < tag);
            previous = tag;
            if (tag is 258 or 297)
            {
                Assert.Equal(3, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset + 2)));
                Assert.Equal(tag == 258 ? 3 : 2, ReadInt(file, offset + 4));
            }
            tags.Add(tag, ReadInt(file, offset + 8));
        }
        next = ReadInt(file, offset);
        return tags;
    }

    /// <summary>以小端格式读取四字节目录数据，测试数据的全部偏移均在有符号整数范围内。</summary>
    /// <param name="file">待检查的文件字节。</param>
    /// <param name="offset">四字节数据的起始位置。</param>
    /// <returns>原始四字节的整数表示。</returns>
    private static int ReadInt(byte[] file, int offset) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
}

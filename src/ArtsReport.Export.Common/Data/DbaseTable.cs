using System.Globalization;
using System.Text;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Data;

/// <summary>写入无备注文件的 dBASE III 表。列宽按 UTF-8 字节数计算，不截断多字节字符。</summary>
internal static class DbaseTable
{
    /// <summary>先确定每列宽度，再逐行写定长字符记录。首列 PAGE 是物理页号，数据列从 F001 开始。</summary>
    /// <param name="rows">允许重新枚举的准备结果投影，不会重新执行查询。</param>
    /// <param name="token">预检和写入期间检查取消。</param>
    /// <returns>以 0x1A 终止的单文件 DBF。语言驱动标志为未指定，读取时请选 UTF-8。</returns>
    /// <exception cref="ReportRenderingException">数量、内容或记录长度不符合 DBF 限制时拒绝生成。</exception>
    internal static byte[] Write(IEnumerable<(int Page, string[] Fields)> rows, CancellationToken token)
    {
        List<int> widths = [10];
        int count = 0;
        foreach (var (_, fields) in rows)
        {
            token.ThrowIfCancellationRequested();
            if (fields.Length > 127) throw new ReportRenderingException("DBF 每行最多支持 127 个数据字段及一个页码。");
            for (int i = 0; i < fields.Length; i++)
            {
                int size = Encoding.UTF8.GetByteCount(fields[i]);
                if (size > 254 || fields[i].Contains('\0'))
                    throw new ReportRenderingException($"DBF 第 {count + 1} 行第 {i + 1} 列超过 254 字节或含空字符。");
                if (widths.Count == i + 1) widths.Add(1);
                widths[i + 1] = Math.Max(widths[i + 1], size);
            }
            count++;
        }

        int recordSize = 1 + widths.Sum();
        int start = 33 + 32 * widths.Count;
        long sizeBytes = start + (long)recordSize * count + 1;
        if (recordSize > 4000 || sizeBytes > Array.MaxLength)
            throw new ReportRenderingException("DBF 的记录超过 4000 字节或文件过大，请减少列数或分批导出。");
        var result = new byte[(int)sizeBytes];
        using var buffer = new MemoryStream(result, writable: true);
        using var writer = new BinaryWriter(buffer);
        var date = DateTime.UtcNow;
        writer.Write((byte)3);
        writer.Write((byte)(date.Year - 1900));
        writer.Write((byte)date.Month);
        writer.Write((byte)date.Day);
        writer.Write(count);
        writer.Write((ushort)start);
        writer.Write((ushort)recordSize);
        for (int i = 0; i < widths.Count; i++)
        {
            int position = 32 + i * 32;
            buffer.Position = position;
            writer.Write(Encoding.ASCII.GetBytes(i == 0 ? "PAGE" : "F" + i.ToString("000", CultureInfo.InvariantCulture)));
            result[position + 11] = (byte)(i == 0 ? 'N' : 'C');
            result[position + 16] = (byte)widths[i];
        }

        result[start - 1] = 13;
        int positionInFile = start;
        foreach (var (page, fields) in rows)
        {
            token.ThrowIfCancellationRequested();
            var record = result.AsSpan(positionInFile, recordSize);
            record.Fill(32);
            Encoding.ASCII.GetBytes(page.ToString(CultureInfo.InvariantCulture).PadLeft(10), record.Slice(1, 10));
            int cursor = 11;
            for (int i = 0; i < fields.Length; i++)
            {
                Encoding.UTF8.GetBytes(fields[i], record.Slice(cursor, widths[i + 1]));
                cursor += widths[i + 1];
            }
            positionInFile += recordSize;
        }
        result[^1] = 26;
        return result;
    }
}

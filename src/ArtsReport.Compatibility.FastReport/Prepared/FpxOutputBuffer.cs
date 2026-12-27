namespace ArtsReport.Compatibility.FastReport;

/// <summary>准备文件输出内存预算在每次写入前检查，不能先分配超大缓冲再通过读回才发现超限。</summary>
internal sealed class FpxOutputBuffer(int maximumBytes) : MemoryStream
{
    private void Check(int count)
    {
        if (count < 0 || Position > maximumBytes - count) throw new InvalidDataException("FPX输出字节超过限额。");
    }
    public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
    public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    { Check(count); return base.WriteAsync(buffer, offset, count, cancellationToken); }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    { Check(buffer.Length); return base.WriteAsync(buffer, cancellationToken); }
}

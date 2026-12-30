using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ArtsReport.Integration.ScriptHosting;

/// <summary>在脚本宿主的匿名管道上传送带版本号的 UTF-8 JSON 帧。双方共用长度检查及源生成契约。</summary>
internal static class ScriptProtocolFrame
{
    // 四字节标识含协议版本，后接小端有符号长度。先检查声明再分配正文，拒绝误输出的控制台文本。
    private const int HeaderSize = 8;
    private const int MaxPayloadBytes = 64 * 1024 * 1024;

    /// <summary>写入一条消息并立即刷出，避免另一端等待尚在缓冲区中的请求或答复。</summary>
    /// <param name="pipe">当前调用独占的可写管道。</param>
    /// <param name="message">本次请求或答复。</param>
    /// <param name="contract">与当前消息对应的源生成序列化契约。</param>
    /// <param name="token">中途取消时必须结束整个会话，不能复用半帧。</param>
    /// <exception cref="InvalidDataException">正文超过单帧上限。</exception>
    internal static async Task WriteAsync<T>(Stream pipe, T message, JsonTypeInfo<T> contract, CancellationToken token)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, contract);
        ValidateLength(body.Length);
        // 行表达式的小帧合并为一次管道写入，减少对端唤醒。整表等大帧避免再复制整段正文。
        int length = body.Length <= 16 * 1024 ? HeaderSize + body.Length : HeaderSize;
        byte[] packet = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            "ARS1"u8.CopyTo(packet);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), body.Length);
            if (length > HeaderSize) body.CopyTo(packet, HeaderSize);
            await pipe.WriteAsync(packet.AsMemory(0, length), token).ConfigureAwait(false);
            if (length == HeaderSize) await pipe.WriteAsync(body, token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
        }
        finally { ArrayPool<byte>.Shared.Return(packet, clearArray: true); }
    }

    /// <summary>完整读取单帧后再解析内容，不接受被截断的 JSON 或版本不匹配的消息。</summary>
    /// <param name="pipe">当前调用独占的可读管道。</param>
    /// <param name="contract">接收端预期的消息契约。</param>
    /// <param name="token">读取取消后必须丢弃当前会话。</param>
    /// <returns>完整请求或答复。仅在两帧之间正常关闭管道时返回空。</returns>
    /// <exception cref="InvalidDataException">帧头、长度或消息无效。</exception>
    internal static async Task<T?> ReadAsync<T>(Stream pipe, JsonTypeInfo<T> contract, CancellationToken token) where T : class
    {
        byte[] header = new byte[HeaderSize];
        int count = await pipe.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, token).ConfigureAwait(false);
        if (count == 0) return null;
        if (count != HeaderSize || !header.AsSpan(0, 4).SequenceEqual("ARS1"u8))
            throw new InvalidDataException("ScriptHost 通信帧不完整或协议版本不匹配，请部署同一版本的宿主。");
        int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        ValidateLength(size);
        byte[] body = new byte[size];
        await pipe.ReadExactlyAsync(body, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(body, contract) ?? throw new InvalidDataException("ScriptHost 返回空消息。");
    }

    /// <summary>统一限制两端单向传输的正文大小，异常中不包含模板、业务数据或脚本。</summary>
    /// <param name="size">序列化后的 UTF-8 字节数，不含帧头。</param>
    /// <exception cref="InvalidDataException">长度为负、为空或超过 64 MiB。</exception>
    private static void ValidateLength(int size)
    {
        if (size is <= 0 or > MaxPayloadBytes)
            throw new InvalidDataException("ScriptHost 通信消息缺失或超过单帧 64 MiB 的限制。");
    }
}

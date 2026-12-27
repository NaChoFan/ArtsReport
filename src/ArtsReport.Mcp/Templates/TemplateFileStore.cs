using System.Security.Cryptography;
using System.Text;

namespace ArtsReport.Mcp;

/// <summary>授权目录内的模板文件存储；版本由实际文件字节计算，配合进程间协作锁保护迭代保存。</summary>
internal sealed class TemplateFileStore(string directory)
{
    internal async Task<(string Content, string Sha256)> ReadAsync(string name)
    {
        string path = Resolve(name);
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 4 * 1024 * 1024) throw new ArgumentException("模板不能超过4MiB。");
        using MemoryStream buffer = new();
        // 在同一个受限快照上计算摘要和解析内容，避免摘要与正文来自两次读取。
        byte[] chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk)) != 0)
        {
            if (buffer.Length + count > 4 * 1024 * 1024) throw new ArgumentException("模板不能超过4MiB。");
            await buffer.WriteAsync(chunk.AsMemory(0, count));
        }
        byte[] bytes = buffer.ToArray();
        using StreamReader reader = new(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (await reader.ReadToEndAsync(), Hash(bytes));
    }

    internal async Task<string> SaveAsync(string name, string content, string? expectedSha256)
    {
        if (expectedSha256 is not null && (expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit)))
            throw new ArgumentException("expectedSha256必须为读取结果中的64位SHA256摘要。");
        string path = Resolve(name);
        string lockPath = Path.Combine(directory, ".artsreport-mcp.lock");
        if (File.Exists(lockPath) && (File.GetAttributes(lockPath) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("模板协作锁不能是链接。");
        // FileShare.None串行化遵守本契约的所有MCP服务；忙时明确失败，由客户端重读后重试。
        await using FileStream coordination = new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (expectedSha256 is not null)
        {
            if (!File.Exists(path)) throw new ArgumentException("TEMPLATE_CONFLICT：原模板已不存在，请重新读取。");
            var snapshot = await ReadAsync(name);
            if (!string.Equals(snapshot.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("TEMPLATE_CONFLICT：模板已被修改，请重新读取并合并后保存。");
        }
        else if (File.Exists(path)) throw new ArgumentException("模板已存在；更新须先读取并提供expectedSha256。");
        byte[] bytes = new UTF8Encoding(false).GetBytes(content);
        if (bytes.Length > 4 * 1024 * 1024) throw new ArgumentException("保存模板不能超过4MiB。");
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes);
            _ = Resolve(name);
            File.Move(temporary, path, overwrite: expectedSha256 is not null);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return Hash(bytes);
    }

    private string Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.IndexOfAny(['/', '\\', ':']) >= 0
            || Path.GetExtension(name) is not (".json" or ".xml" or ".frx"))
            throw new ArgumentException("只允许模板目录下的单一json/xml/frx文件名。");
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("模板目录不能经过链接。");
        string path = Path.Combine(directory, name);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new ArgumentException("模板文件不能是链接。");
        return path;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

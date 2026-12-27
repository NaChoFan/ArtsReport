namespace FastReport;

/// <summary>旧宿主可从载入的本地模板旁读取随模板交付的小位图。范围由加载路径确定，不跟随设计器的另存路径。</summary>
internal static class LocalPictureReader
{
    /// <summary>仅允许同目录绝对路径的普通 PNG 或 JPEG。拒绝网络、设备名、备用流、路径穿越及链接。</summary>
    /// <param name="directory">宿主实际加载模板所在的目录。</param>
    /// <param name="file">已匹配图片字典行中的完整文件名。</param>
    /// <returns>供统一位图校验器使用的有界字节数组；越界或文件不可用时不提供数据。</returns>
    internal static byte[]? Read(string directory, string file)
    {
        if (file.Length is < 7 or > 1024 || directory.Length <= 3 || !char.IsAsciiLetter(file[0])
            || file[1] != ':' || file[2] != '\\' || file.AsSpan(2).Contains(':')
            || !string.Equals(Path.GetDirectoryName(file), directory, StringComparison.OrdinalIgnoreCase)) return null;

        string name = Path.GetFileName(file);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string extension = Path.GetExtension(name);
        if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            // 只在本地固定磁盘查找明确存在的目录项，避免以保留设备名尝试打开句柄。
            if (new DriveInfo(file[..3]).DriveType != DriveType.Fixed) return null;
            DirectoryInfo root = new(directory);
            for (DirectoryInfo? folder = root; folder is not null; folder = folder.Parent)
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            var entry = root.EnumerateFiles(name, SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            if (entry is null || (entry.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            using var stream = entry.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 8 or > 8 * 1024 * 1024) return null;
            byte[] data = new byte[checked((int)stream.Length)];
            stream.ReadExactly(data);
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

using System.IO;
using FastReport;

namespace ArtsReport.Desktop.ProductTests.Compatibility;

/// <summary>检查旧宿主从当前模板旁取得字节的边界。文件内容还要由原有图片解码器独立校验。</summary>
internal static class LegacyPictureChecks
{
    /// <summary>只创建私有临时样本，不打开任何外部位置。</summary>
    /// <param name="root">当前测试独占的本地目录。</param>
    internal static void Run(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
        byte[] fixture = [137, 80, 78, 71, 13, 10, 26, 10];
        string file = Path.Combine(folder, "色块.png");
        File.WriteAllBytes(file, fixture);
        if (LocalPictureReader.Read(folder, file) is not { } found || !fixture.SequenceEqual(found))
            throw new InvalidOperationException("未取得模板同目录图片字节。");

        string textFile = Path.Combine(folder, "other.txt");
        File.WriteAllBytes(textFile, fixture);
        string outside = Path.Combine(root, "色块.png");
        File.WriteAllBytes(outside, fixture);
        string[] denied = [outside, textFile, file + ":stream", "色块.png", Path.Combine(folder, "..", "色块.png"),
            Path.Combine(folder, "missing.png"), "https://invalid.example/色块.png", @"\\invalid.example\share\色块.png"];
        if (denied.Any(path => LocalPictureReader.Read(folder, path) is not null))
            throw new InvalidOperationException("旧宿主图片路径超出了资源目录或扩展名限制。");
    }
}

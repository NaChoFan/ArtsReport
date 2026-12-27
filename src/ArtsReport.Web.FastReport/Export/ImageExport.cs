using ArtsReport.Web.Protocol;

namespace FastReport.Export.Image;

/// <summary>兼容连续流和分页文件两种导出契约，流的生命周期由调用方管理。</summary>
public sealed class ImageExport
{
    private readonly List<string> _files = new();
    /// <summary>当前只支持 PNG。</summary>
    public ImageExportFormat ImageFormat { get; set; }
    /// <summary>本次成功导出的文件名，顺序为物理页码。</summary>
    public IReadOnlyList<string> GeneratedFiles => _files;

    /// <summary>验证格式和非空结果并重置历史文件清单。</summary>
    private void Reset(EngineOutput result)
    {
        _files.Clear();
        if (ImageFormat != ImageExportFormat.Png) throw new NotSupportedException("仅支持 PNG 图片。");
        if (result.Pages.Length == 0) throw new InvalidOperationException("报表没有可打印的页面。");
    }

    /// <summary>单张或多页纵向拼接的 PNG 流。</summary>
    internal void Write(EngineOutput result, Stream stream)
    {
        Reset(result);
        stream.Write(result.Continuous ?? result.Pages[0]);
    }

    /// <summary>按页创建独立文件，失败仅撤销本次新建的文件，不覆盖已有数据。</summary>
    internal void Write(EngineOutput result, string path)
    {
        Reset(result);
        try
        {
            for (int i = 0; i < result.Pages.Length; i++)
            {
                string file = i == 0 ? path : Path.ChangeExtension(path, $"{i + 1}.png");
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                _files.Add(file);
                stream.Write(result.Pages[i]);
            }
        }
        catch
        {
            foreach (string file in _files) File.Delete(file);
            _files.Clear();
            throw;
        }
    }
}

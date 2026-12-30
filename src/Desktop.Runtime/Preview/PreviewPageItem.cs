using System.ComponentModel;

namespace ArtsReport.Desktop.Runtime.Preview;

/// <summary>物理页的轻量绑定项。只在首次显示或再次命中缓存时持有实际图像。</summary>
/// <typeparam name="TImage">桌面框架使用的位图类型。</typeparam>
/// <param name="index">从零开始的物理页下标。</param>
internal class PreviewPageItem<TImage>(int index) : INotifyPropertyChanged where TImage : class
{
    private TImage? _image;

    /// <summary>从零开始的物理页下标，用于直接定位布局页。</summary>
    internal int Index { get; } = index;

    /// <summary>选页控件中的物理页名称。</summary>
    public string Name => $"第 {Index + 1} 页";

    /// <summary>本页的预览图像。解码完成和淘汰时均通知绑定视图。</summary>
    public TImage? Image
    {
        get => _image;
        internal set
        {
            var previous = _image;
            _image = value;
            PropertyChanged?.Invoke(this, new(nameof(Image)));
            (previous as IDisposable)?.Dispose();
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>未配置模板的页码选择框直接显示物理页名称。</summary>
    public override string ToString() => Name;
}

using System.ComponentModel;
using System.Globalization;
using ArtsReport.Printing.Core;

namespace ArtsReport.Avalonia.Preview;

/// <summary>单次预览的选机草稿。仅接受已列出的队列和合法份数，不保存为模板或系统默认值。</summary>
internal sealed class PrinterSelection : INotifyPropertyChanged
{
    private string? _selected;
    private string _copies = "1";

    /// <summary>根据准备时的目标预选设备。模板未指定才使用系统默认，指定设备失效时等待用户手动改选。</summary>
    /// <param name="scope">待打印的整单或新增范围及页数。</param>
    /// <param name="printers">本次用户触发查询得到的队列快照。</param>
    /// <param name="preferred">当前准备批次的首选打印机。</param>
    /// <exception cref="InvalidOperationException">系统没有可供选择的设备。</exception>
    internal PrinterSelection(string scope, IReadOnlyList<PrinterInfo> printers, string? preferred)
    {
        Scope = scope;
        Queues = printers.Select(item => item.Name).Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (Queues.Count == 0) throw new InvalidOperationException("没有可用打印机，请在系统中添加队列后重试。");
        string? initial = string.IsNullOrWhiteSpace(preferred)
            ? printers.FirstOrDefault(item => item.IsDefault)?.Name : preferred;
        _selected = Queues.FirstOrDefault(name => string.Equals(name, initial, StringComparison.OrdinalIgnoreCase));
        if (_selected is null && !string.IsNullOrWhiteSpace(preferred))
            MissingTarget = $"未找到报表指定的打印机“{preferred}”，请手动选择本次目标。";
    }

    /// <summary>当前预览的输出范围及页数，不随选择设备而改变。</summary>
    public string Scope { get; }

    /// <summary>查询到的真实队列，不添加虚构的默认项。</summary>
    public IReadOnlyList<string> Queues { get; }

    /// <summary>指定目标不存在时显示的提示，普通选机不显示。</summary>
    public string? MissingTarget { get; }

    /// <summary>当前是否需要提示原打印机不可用。</summary>
    public bool ShowMissingTarget => MissingTarget is not null;

    /// <summary>本次选择的队列名，未选中时不可提交。</summary>
    public string? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            PropertyChanged?.Invoke(this, new(nameof(CanConfirm)));
        }
    }

    /// <summary>用户输入的原始份数，保留临时空内容，避免解析失败时沿用旧数字。</summary>
    public string Copies
    {
        get => _copies;
        set
        {
            if (_copies == value) return;
            _copies = value;
            PropertyChanged?.Invoke(this, new(nameof(Copies)));
            PropertyChanged?.Invoke(this, new(nameof(CanConfirm)));
        }
    }

    /// <summary>队列可用且份数为 1 至 99 的整数时才可确认。</summary>
    public bool CanConfirm => Selected is not null && Queues.Contains(Selected) && ParseCopies() is >= 1 and <= 99;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>只解析十进制整数，不把小数、负数和空白视作一份。</summary>
    /// <returns>解析失败时返回不合法的零份。</returns>
    private int ParseCopies() => int.TryParse(Copies, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 0;

    /// <summary>确认后再次检查完整选择，拒绝空设备和不受支持的份数。</summary>
    /// <returns>仅含队列和份数的独立本次作业设置。</returns>
    internal PrintOptions Read() => CanConfirm
        ? new PrintOptions { PrinterName = Selected, Copies = ParseCopies() }
        : throw new InvalidOperationException("请从列表选择打印机，并输入 1 至 99 的整数份数。");
}

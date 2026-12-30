using ArtsReport.Printing.Core;

namespace ArtsReport.Printing.Platform;

/// <summary>一次逐联打印的提交记录。仅以后端明确返回成功的作业计算已提交数量。</summary>
/// <param name="options">本次批量作业的总份数、目标队列，在首个联次提交前固定。</param>
internal sealed class NamedCopyReceipt(PrintOptions options)
{
    private readonly int _total = options.Copies;
    private readonly string _target = string.IsNullOrWhiteSpace(options.PrinterName) ? "系统默认队列" : $"打印队列“{options.PrinterName}”";
    private readonly List<string> _accepted = [];

    /// <summary>记录一份明确回执。确认拒绝或全部受理即终止本批次，拒绝时保留后端原因。</summary>
    /// <param name="result">当前联次的后端受理结果。</param>
    /// <returns>批次结束时返回汇总结果，仍需提交下一份时返回空。</returns>
    internal PrintResult? Record(PrintResult result)
    {
        if (!result.Success)
            return new PrintResult(false, Summary($"第 {_accepted.Count + 1} 份被拒绝。", _total - _accepted.Count - 1, result.Message));

        _accepted.Add(result.Message);
        return _accepted.Count == _total ? new PrintResult(true, Summary("实际出纸请查看设备状态。", 0, "")) : null;
    }

    /// <summary>中断期间只将已进入后端且无回执的当前联次标为未知。</summary>
    /// <param name="attempted">本联是否已调用打印后端。</param>
    /// <param name="reason">原始错误或取消原因。</param>
    /// <returns>包含已受理、状态未知和未尝试份数的中文说明。</returns>
    internal string Interrupted(bool attempted, string reason)
    {
        int next = _accepted.Count + 1;
        return attempted
            ? Summary($"第 {next} 份提交状态未知。", _total - next, reason)
            : Summary($"第 {next} 份提交前已中断。", _total - _accepted.Count, reason);
    }

    /// <summary>整批数量置于首行。相同的驱动回复只显示一次，保留不同的队列作业编号供查验。</summary>
    /// <param name="status">当前联次的终态或全部受理说明。</param>
    /// <param name="pending">尚未交给后端的份数。</param>
    /// <param name="reason">未完成时的后端原因，成功可留空。</param>
    /// <returns>面向操作员的批次回执，不把队列接收视作物理出纸。</returns>
    private string Summary(string status, int pending, string reason)
    {
        string message = $"{_target}共 {_total} 份，已提交 {_accepted.Count} 份。{status}";
        if (pending > 0) message += $"另有 {pending} 份未尝试。";
        if (_accepted.Count != _total) message += $"请先核对队列，勿重复提交。{reason}";
        if (_accepted.Count == 0) return message;
        string details = _accepted.All(item => item == _accepted[0])
            ? $"每份回执：{_accepted[0]}"
            : string.Join(Environment.NewLine, _accepted.Select((item, i) => $"第 {i + 1} 份回执：{item}"));
        return message + Environment.NewLine + details;
    }
}

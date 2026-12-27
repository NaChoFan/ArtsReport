namespace ArtsReport.Compatibility.FastReport;

/// <summary>一次读取的不可变限额快照与计数，防止调用方中途修改Options放宽正在执行的操作。</summary>
internal sealed class FpxReadBudget
{
    private readonly int _maximumDepth;
    private readonly int _maximumNodes;
    private readonly long _maximumCharacters;
    private int _inputNodes;
    private int _expandedNodes;
    private long _characters;

    internal FpxReadBudget(FpxReadOptions options, CancellationToken cancellationToken = default)
    {
        CancellationToken = cancellationToken;
        MaximumBytes = options.MaximumBytes; _maximumDepth = options.MaximumDepth;
        _maximumNodes = options.MaximumNodes; _maximumCharacters = options.MaximumExpandedCharacters;
        if (MaximumBytes <= 0 || _maximumDepth is < 1 or > 256 || _maximumNodes <= 0 || _maximumCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "FPX限额须为正数，深度须在1至256之间。");
    }

    internal int MaximumBytes { get; }
    internal CancellationToken CancellationToken { get; }

    internal void InputNode(int depth)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (depth > _maximumDepth || _inputNodes == _maximumNodes) throw new InvalidDataException("FPX输入深度或节点数量超过限额。");
        _inputNodes++;
    }

    internal void ExpandedNode()
    {
        if (_expandedNodes == _maximumNodes) throw new InvalidDataException("FPX展开对象数量超过限额。");
        _expandedNodes++;
    }

    internal void Characters(long count)
    {
        if (count > _maximumCharacters - _characters) throw new InvalidDataException("FPX别名展开后的字符数量超过限额。");
        _characters += count;
    }
}

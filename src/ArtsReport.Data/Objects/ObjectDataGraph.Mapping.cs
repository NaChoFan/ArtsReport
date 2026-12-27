using System.Globalization;
using System.Text;

namespace ArtsReport.Data;

public sealed partial class ObjectDataGraph
{
    /// <summary>按稳定ReferenceName映射已有模板内部源名，返回新计划；不改原计划、不枚举业务序列，也不合并或改写模板。</summary>
    /// <param name="names">键为完整注册路径，值为已有模板Name。可部分映射，未指定节点保留当前名；整组预检未知路径、非法名和大小写碰撞。</param>
    /// <returns>共用宿主根序列与只读类型元数据的新计划。关系端点随名称更新，但ReferenceName、生成关系身份及字段不变；两份计划没有共享行缓存。</returns>
    public ObjectDataGraph WithDataSourceNames(IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Dictionary<string, string> requested = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in names)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pair.Key);
            if (!_nodes.Any(node => string.Equals(node.ReferenceName, pair.Key, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("对象图名称映射包含未知ReferenceName，不能按当前内部名或别名猜测。", nameof(names));
            if (!IsMappedName(pair.Value)) throw new ArgumentException("对象图内部源名须为不含点号/空白/括号或不可见格式字符的标识符。", nameof(names));
            if (!requested.TryAdd(pair.Key, pair.Value)) throw new ArgumentException("对象图名称映射包含大小写重复的注册路径。", nameof(names));
        }

        // 在生成任何新节点前检查最终名称集合；允许整组名称交换，不能按单个节点顺序误判碰撞。
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        foreach (Node node in _nodes)
            if (!used.Add(requested.GetValueOrDefault(node.ReferenceName, node.Name)))
                throw new ArgumentException("对象图映射后的内部源名存在大小写碰撞，包括未映射节点。", nameof(names));

        Dictionary<Node, Node> copies = new(ReferenceEqualityComparer.Instance);
        foreach (Node node in _nodes)
            copies.Add(node, node with
            {
                Name = requested.GetValueOrDefault(node.ReferenceName, node.Name),
                Parent = node.Parent is null ? null : copies[node.Parent],
            });
        return new(_source, _nodes.Select(node => copies[node]).ToArray(), _maximumRows);
    }

    /// <summary>支持中文及Unicode字母/组合标记的内部标识符，不把点分路径、显示空格或不可见格式字符写进FRX源名。</summary>
    private static bool IsMappedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        bool first = true;
        foreach (Rune rune in name.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            bool letter = Rune.IsLetter(rune) || category == UnicodeCategory.LetterNumber || rune.Value == '_';
            if (!letter && (first || (!Rune.IsDigit(rune) && category is not (UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)))) return false;
            first = false;
        }
        return !first;
    }
}

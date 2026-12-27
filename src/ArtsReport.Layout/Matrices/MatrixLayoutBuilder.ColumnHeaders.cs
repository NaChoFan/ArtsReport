using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>原生列标题树按父路径覆盖所属内层汇总；汇总位于下一层并纵跨剩余层，不把模板跨度当输出数。</summary>
    private static IEnumerable<TableLayoutCell> CreateNativeColumnHeaderCells(IReadOnlyList<MatrixColumnEntry> entries,
        (int Level, int Count) layer, MatrixObject matrix, CancellationToken cancellationToken)
    {
        int index = 0;
        while (index < entries.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            if (entry.IsSubtotal && entry.SubtotalLevel < layer.Level)
            {
                bool anchor = layer.Level == entry.SubtotalLevel + 1;
                var template = matrix.Appearance?.Headers.ElementAtOrDefault(layer.Level)?.Subtotals.ElementAtOrDefault(entry.SubtotalLevel);
                var total = CreateCell(anchor ? NativeColumnTotalLabel(template, matrix.ColumnSubtotalText) : string.Empty);
                total.RowSpan = anchor ? layer.Count - layer.Level : 1;
                yield return total;
                index++;
                continue;
            }

            int span = 1;
            while (index + span < entries.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var next = entries[index + span];
                if ((next.IsSubtotal && next.SubtotalLevel < layer.Level)
                    || !HasSamePrefix(entry.PrefixKey, next.PrefixKey, layer.Level + 1)) break;
                span++;
            }
            var cell = CreateCell(entry.PrefixKey.Values[layer.Level]);
            cell.ColumnSpan = span;
            yield return cell;
            index += span;
        }
    }

    /// <summary>只使用明确静态的汇总文字；字段占位或表达式不能替代业务维度值。</summary>
    private static string NativeColumnTotalLabel(TableCell? template, string fallback) =>
        template is not null && string.IsNullOrEmpty(template.Expression) && !string.IsNullOrWhiteSpace(template.Text) ? template.Text : fallback;
}

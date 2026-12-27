using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 在布局期间跟踪 <see cref="ReportDocument.Totals"/> 的逐行累计、条件筛选与按带重置状态。
/// </summary>
internal sealed class ReportTotalTracker
{
    private readonly List<TotalSlot> _slots;

    public ReportTotalTracker(IReadOnlyList<ReportTotal> definitions, ReportExecutionContext context)
    {
        _slots = definitions
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => new TotalSlot(item))
            .ToList();
        SyncAll(context);
    }

    public bool HasTotals => _slots.Count > 0;

    /// <summary>在数据带执行当前行前累计匹配的运行汇总。</summary>
    public void Accumulate(ReportBand band, ReportLayoutOptions options)
    {
        if (_slots.Count == 0) return;

        foreach (TotalSlot slot in _slots)
        {
            if (!MatchesEvaluator(slot.Definition, band)) continue;
            if (!EvaluateCondition(slot.Definition.Condition, options)) continue;

            object? evaluated = null;
            if (slot.Definition.TotalType != ReportTotalKind.Count && !string.IsNullOrWhiteSpace(slot.Definition.Expression))
            {
                evaluated = EvaluateRaw(slot.Definition.Expression, options);
            }

            slot.Add(evaluated);
            options.ExecutionContext.SetTotalValue(slot.Definition.Name, slot.GetCurrentValue());
        }
    }

    /// <summary>在目标输出带完成布局后，按 ResetAfterPrint 重置绑定到该带的汇总。</summary>
    public void NotifyBandPrinted(ReportBand band, ReportExecutionContext context)
    {
        if (_slots.Count == 0) return;

        foreach (TotalSlot slot in _slots)
        {
            if (!slot.Definition.ResetAfterPrint) continue;
            if (string.IsNullOrWhiteSpace(slot.Definition.PrintOnBandName)) continue;
            if (!string.Equals(slot.Definition.PrintOnBandName, band.Name, StringComparison.OrdinalIgnoreCase)) continue;

            slot.Reset();
            context.SetTotalValue(slot.Definition.Name, slot.GetCurrentValue());
        }
    }

    private void SyncAll(ReportExecutionContext context)
    {
        context.ClearTotals();
        foreach (TotalSlot slot in _slots)
        {
            context.SetTotalValue(slot.Definition.Name, slot.GetCurrentValue());
        }
    }

    private static bool MatchesEvaluator(ReportTotal definition, ReportBand band)
    {
        if (string.IsNullOrWhiteSpace(definition.EvaluatorBandName))
        {
            return band.Kind == ReportBandKind.Data;
        }

        return string.Equals(definition.EvaluatorBandName, band.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool EvaluateCondition(string? condition, ReportLayoutOptions options)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        object? result = EvaluateRaw(condition, options);
        return result switch
        {
            bool flag => flag,
            string text when bool.TryParse(text, out bool parsed) => parsed,
            _ => false,
        };
    }

    private static object? EvaluateRaw(string expression, ReportLayoutOptions options)
    {
        if (options.EvaluateExpression is not null)
        {
            return options.EvaluateExpression(expression, options.ExecutionContext);
        }

        string trimmed = expression.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']')) trimmed = trimmed[1..^1].Trim();
        if (trimmed.StartsWith("Parameters.", StringComparison.OrdinalIgnoreCase))
        {
            return options.ExecutionContext.Parameters.Get(trimmed["Parameters.".Length..]);
        }

        return options.ExecutionContext.GetCurrentFieldValue(BandRowProcessor.NormalizeField(trimmed, options.ExecutionContext.CurrentDataSourceName));
    }

    private sealed class TotalSlot(ReportTotal definition)
    {
        private decimal _sum;
        private int _count;
        private decimal? _min;
        private decimal? _max;
        private readonly HashSet<string> _distinct = new(StringComparer.Ordinal);

        public ReportTotal Definition { get; } = definition;

        public void Add(object? value)
        {
            switch (Definition.TotalType)
            {
                case ReportTotalKind.Count:
                    _count++;
                    break;
                case ReportTotalKind.CountDistinct:
                    if (value is not null && value is not DBNull)
                    {
                        _distinct.Add(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                    }

                    break;
                case ReportTotalKind.Sum:
                case ReportTotalKind.Avg:
                case ReportTotalKind.Min:
                case ReportTotalKind.Max:
                    if (TryToDecimal(value, out decimal number))
                    {
                        _sum += number;
                        _count++;
                        _min = _min is null ? number : Math.Min(_min.Value, number);
                        _max = _max is null ? number : Math.Max(_max.Value, number);
                    }

                    break;
            }
        }

        public object GetCurrentValue()
        {
            return Definition.TotalType switch
            {
                ReportTotalKind.Count => _count,
                ReportTotalKind.CountDistinct => _distinct.Count,
                ReportTotalKind.Sum => _sum,
                ReportTotalKind.Avg => _count == 0 ? 0m : _sum / _count,
                ReportTotalKind.Min => _min ?? 0m,
                ReportTotalKind.Max => _max ?? 0m,
                _ => 0m,
            };
        }

        public void Reset()
        {
            _sum = 0m;
            _count = 0;
            _min = null;
            _max = null;
            _distinct.Clear();
        }

        private static bool TryToDecimal(object? value, out decimal number)
        {
            number = 0m;
            if (value is null or DBNull) return false;
            return value switch
            {
                decimal d => (number = d) == d,
                int i => (number = i) == i,
                long l => (number = l) == l,
                short s => (number = s) == s,
                byte b => (number = b) == b,
                double dbl when double.IsFinite(dbl) => (number = (decimal)dbl) == number,
                float flt when float.IsFinite(flt) => (number = (decimal)flt) == number,
                string text => decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out number),
                _ => decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out number),
            };
        }
    }
}

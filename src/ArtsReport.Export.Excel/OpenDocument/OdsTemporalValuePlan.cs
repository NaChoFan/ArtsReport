namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>在格式登记时捕获各数值段的时间语义与已规范条件，写格时只比较原数值，不重扫格式。</summary>
internal sealed class OdsTemporalValuePlan
{
    private readonly OdsTemporalValueKind[] _kinds;
    private readonly Func<double, bool>[] _matches;

    /// <summary>从完整段位及条件捕获不可变的编码规则；空文字段的语义为None。</summary>
    /// <param name="sections">已经验证且含时间字段的完整数值段。</param>
    /// <param name="conditions">比段数少一的规范有限比较。</param>
    internal OdsTemporalValuePlan(IReadOnlyList<OdsNumericFormatSection> sections, IReadOnlyList<string> conditions)
    {
        _kinds = sections.Select(section => section.TemporalKind).ToArray();
        _matches = new Func<double, bool>[conditions.Count];
        for (int index = 0; index < conditions.Count; index++)
        {
            var compiled = OdsNumericCondition.Compile(conditions[index]);
            _matches[index] = compiled.Match;
            RequiresSerialPreservation |= compiled.Limit != 0;
        }
    }

    /// <summary>非零阈值要求原Excel序号，早期日历转成ODF日期后存在一天偏移，不能冒充相同比较。</summary>
    internal bool RequiresSerialPreservation { get; }

    /// <summary>按原始有限数值选择编码语义，不修改数值符号或提前选定输出样式。</summary>
    /// <param name="value">准备布局中的原数值。</param>
    /// <returns>第一个命中段或末段的编码语义。</returns>
    internal OdsTemporalValueKind SelectKind(double value)
    {
        for (int index = 0; index < _matches.Length; index++)
            if (_matches[index](value)) return _kinds[index];
        return _kinds[^1];
    }
}

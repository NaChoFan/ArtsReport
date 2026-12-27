namespace ArtsReport.Layout;

public static partial class RichTextPlainTextConverter
{
    /// <summary>可读目标才能激活Unicode分支；字体/颜色表忽略正文但可读取选中的元数据。</summary>
    private static bool CanSelectUnicode(RtfState state) => !state.Suppressed
        && (!state.Ignorable || state.InFontTable && !state.SkipFontName || state.ColorTable is not null && !state.SkipColorTable);

    /// <summary>upr拥有者只接收两个子目标，不把目标间缩进或ANSI后备混入输出。</summary>
    private static bool CanReadRtfText(RtfState state) => !state.Suppressed && state.Alternative is null
        && (!state.Ignorable || CanReadFontName(state));

    /// <summary>保存父组再初始化子组头；首ANSI分支完全抑制，第二分支只允许头部ud激活。</summary>
    private static void EnterRtfGroup(ref RtfState state, Stack<RtfState> groups)
    {
        RtfState parent = state;
        parent.UnicodeHeaderAllowed = false;
        groups.Push(parent);
        bool allowed = CanSelectUnicode(state);
        var owner = state.Alternative;
        if (owner is not null) { owner.Branches++; state.Suppressed = true; allowed &= owner.Branches == 2; }
        state.Alternative = null;
        state.UnicodeHeaderAllowed = allowed;
        state.UnicodeHeaderIgnorable = parent.Ignorable;
        state.UnicodeHeaderSkipFontName = parent.SkipFontName;
        state.UnicodeHeaderSkipColorTable = parent.SkipColorTable;
        state.UnicodeHeaderSuppressed = parent.Suppressed;
        state.UnicodeBranchOwner = owner is { Branches: 2 } ? owner : null;
    }

    /// <summary>ud仅在组头被识别，绝不在未知目标中途重新打开输出；独立已知ud目标也可使用。</summary>
    private static bool ReadUnicodeAlternative(string word, ref RtfState state)
    {
        if (word.Equals("ud", StringComparison.OrdinalIgnoreCase) && state.UnicodeHeaderAllowed)
        {
            state.Ignorable = state.UnicodeHeaderIgnorable;
            state.SkipFontName = state.UnicodeHeaderSkipFontName;
            state.SkipColorTable = state.UnicodeHeaderSkipColorTable;
            state.Suppressed = state.UnicodeHeaderSuppressed;
            if (state.UnicodeBranchOwner is { } owner) owner.UnicodeAccepted = true;
            state.UnicodeHeaderAllowed = false; state.UnicodeBranchOwner = null; return true;
        }
        state.UnicodeHeaderAllowed = false;
        if (!word.Equals("upr", StringComparison.OrdinalIgnoreCase) || !CanSelectUnicode(state)) return false;
        if (state.Alternative is not null) throw new ReportLayoutException("RTF upr目标重复声明，必须使用独立分组。");
        state.Alternative = new(); return true;
    }

    /// <summary>双分支结构损坏时明确报错，不以ANSI降级或空输出掩盖Unicode内容丢失。</summary>
    private static void ValidateUnicodeAlternative(RtfState state)
    {
        if (state.Alternative is { } owner && (owner.Branches != 2 || !owner.UnicodeAccepted))
            throw new ReportLayoutException("RTF upr必须包含ANSI和有效ud Unicode两个子目标。");
    }

    /// <summary>同一upr组由父栈与子组共享计数；只记录结构，不缓存业务正文或表达式结果。</summary>
    private sealed class RtfUnicodeAlternative
    {
        /// <summary>直接子组数量，嵌套组不计为并列分支。</summary>
        internal int Branches { get; set; }
        /// <summary>第二子组的合法头部ud已被读取，不依赖是否产生可见文字。</summary>
        internal bool UnicodeAccepted { get; set; }
    }
}

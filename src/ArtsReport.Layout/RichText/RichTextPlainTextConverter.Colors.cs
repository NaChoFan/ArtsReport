namespace ArtsReport.Layout;

public static partial class RichTextPlainTextConverter
{
    /// <summary>颜色表元数据与正文颜色引用分离；忽略目标及未选Unicode分支均不能注册或修改颜色表。</summary>
    private static void ReadColorControl(string word, int? parameter, ref RtfState state, List<string?> colors)
    {
        if (state.Suppressed || state.Alternative is not null) return;
        if (word.Equals("colortbl", StringComparison.OrdinalIgnoreCase) && !state.Ignorable)
        {
            colors.Clear(); state.ColorTable = new(colors); state.SkipColorTable = false; state.Ignorable = true; return;
        }
        if (!CanReadRtfColor(state)) return;
        if (IgnoredDestinations.Contains(word) && !word.Equals("colortbl", StringComparison.OrdinalIgnoreCase))
        { state.SkipColorTable = true; return; }
        state.ColorTable!.SetChannel(word, parameter);
    }

    /// <summary>仅当前选中、未忽略的颜色目标可提交通道或分号，不把普通正文中的控制字当表定义。</summary>
    private static bool CanReadRtfColor(RtfState state) => !state.Suppressed && state.Alternative is null
        && state.ColorTable is not null && !state.SkipColorTable;

    /// <summary>同一表的分隔状态跨正常子组共享，忽略标记仍按组恢复；分号不能因弹栈而重复提交。</summary>
    private sealed class RtfColorTable(List<string?> colors)
    {
        private int _red, _green, _blue;
        private bool _hasDefinition;

        /// <summary>通道无序/省略均合法；省略值为零，有限越界钳制，正整数溢出沿用255兼容策略。</summary>
        internal void SetChannel(string word, int? value)
        {
            int channel = Math.Clamp(value ?? 255, 0, 255);
            switch (word.ToLowerInvariant())
            {
                case "red": _red = channel; break;
                case "green": _green = channel; break;
                case "blue": _blue = channel; break;
                default: return;
            }
            _hasDefinition = true;
        }

        /// <summary>每个原文分号都占一个索引；空定义为自动色，显式零通道为黑色，然后清空本条目。</summary>
        internal void FinishEntry()
        {
            colors.Add(_hasDefinition ? $"#{_red:X2}{_green:X2}{_blue:X2}" : null);
            _red = _green = _blue = 0; _hasDefinition = false;
        }

        /// <summary>离开表或结束文件前检查最后定义，不能偷偷补分号并改变模板索引。</summary>
        internal void ValidateComplete()
        {
            if (_hasDefinition) throw new ReportLayoutException("RTF颜色表中的颜色定义必须以分号结束。");
        }
    }
}

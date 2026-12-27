using System.Globalization;

namespace ArtsReport.Printing.Core;

/// <summary>统一校验一基打印页码并生成只读零基页索引；纯计算，不查询打印机、读取文件或提交任务。</summary>
public static class PrintPageRange
{
    /// <summary>页码范围文本的最大字符数，包含空白，避免无限输入或大量分隔片段。</summary>
    public const int MaximumTextLength = 1024;

    /// <summary>默认最多展开10000个所选页位置，重复页同样计数，防止小范围文本产生巨大数组。</summary>
    public const int DefaultMaximumSelectedPages = 10000;

    /// <summary>只检查格式及实际页数边界，不展开区间；可用于预览确认前校验巨大但合法的范围。</summary>
    /// <param name="range">空值/空白表示全部；其他为一基页码或闭区间，如1-3,5。</param>
    /// <param name="pageCount">本批实际总页数，允许0；0页仅接受空值/空白范围。</param>
    public static void Validate(string? range, int pageCount) => ParseSegments(range, pageCount);

    /// <summary>生成只读零基页索引，保留输入顺序和重复页，不排序/去重、不将份数乘入页范围。</summary>
    /// <param name="range">一基范围文本，空值/空白表示全部。</param>
    /// <param name="pageCount">同批实际总页数，不能使用模板页数代替准备后的页数。</param>
    /// <param name="maximumSelectedPages">展开上限，必须为1至100000；超限先拒绝，不分配结果数组。</param>
    /// <returns>调用方不能通过IList改写的零基页索引集合；不是已执行打印的凭据。</returns>
    public static IReadOnlyList<int> SelectPages(string? range, int pageCount, int maximumSelectedPages = DefaultMaximumSelectedPages)
    {
        if (maximumSelectedPages is < 1 or > 100000)
            throw new ArgumentOutOfRangeException(nameof(maximumSelectedPages), "展开页数上限必须在1至100000之间。");
        PageInterval[] segments = ParseSegments(range, pageCount);
        long total = 0;
        foreach (PageInterval segment in segments)
        {
            // 先提升为long再相减；Int32最大页码和重复区间不能溢出为负数绕过上限。
            total += (long)segment.Last - segment.First + 1;
            if (total > maximumSelectedPages)
                throw new ArgumentException($"选中页位置数量超过本次上限{maximumSelectedPages}，未展开页数组。", nameof(range));
        }

        int[] pages = new int[(int)total];
        int offset = 0;
        foreach (PageInterval segment in segments)
            for (long page = segment.First; page <= segment.Last; page++)
                pages[offset++] = checked((int)(page - 1));
        return Array.AsReadOnly(pages);
    }

    /// <summary>校验和展开必须共用此解析入口；内部始终保留一基闭区间，避免两条路径解释不同。</summary>
    private static PageInterval[] ParseSegments(string? range, int pageCount)
    {
        if (pageCount < 0) throw new ArgumentOutOfRangeException(nameof(pageCount), "实际页数不能为负数。");
        if (range?.Length > MaximumTextLength) throw new ArgumentException($"打印页码范围不能超过{MaximumTextLength}个字符。", nameof(range));
        if (string.IsNullOrWhiteSpace(range)) return pageCount == 0 ? [] : [new(1, pageCount)];

        string[] parts = range.Split(',', StringSplitOptions.TrimEntries);
        PageInterval[] segments = new PageInterval[parts.Length];
        for (int index = 0; index < parts.Length; index++)
        {
            string[] ends = parts[index].Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2 || !TryPage(ends[0], pageCount, out int first)) throw InvalidRange(pageCount);
            int last = first;
            if (ends.Length == 2 && (!TryPage(ends[1], pageCount, out last) || last < first)) throw InvalidRange(pageCount);
            segments[index] = new(first, last);
        }

        return segments;
    }

    private static bool TryPage(string text, int pageCount, out int page) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1 && page <= pageCount;

    private static ArgumentException InvalidRange(int pageCount) => new(
        $"打印页码范围无效；请输入1至{pageCount}内的页码或正序区间，例如1-3,5，不能留空段。", "range");

    private readonly record struct PageInterval(int First, int Last);
}

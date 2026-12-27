using System.Text;

namespace ArtsReport.Export.Common.Data;

/// <summary>使用同一行序输出可检索纯文本或 XeLaTeX 文档，保留无数据的物理页。</summary>
internal static class TextDocument
{
    /// <summary>每个物理页以独立段落写入，文本按行以制表符分隔，TeX 为每行建立等宽列。</summary>
    /// <param name="rows">已排版页面上的逻辑记录。</param>
    /// <param name="pageCount">包括空页在内的物理总页数。</param>
    /// <param name="tex">启用 TeX 时使用 ctexart 自动选择可用中文字体。</param>
    /// <param name="token">按页和按行检查取消。</param>
    /// <returns>无 BOM 的 UTF-8 字节。</returns>
    internal static byte[] Write(IEnumerable<(int Page, string[] Fields)> rows, int pageCount, bool tex, CancellationToken token)
    {
        var text = new StringBuilder();
        if (tex)
        {
            text.AppendLine(@"\documentclass[UTF8]{ctexart}");
            text.AppendLine(@"\usepackage{tabularx}");
            text.AppendLine(@"\pagestyle{empty}\setlength{\parindent}{0pt}");
            text.AppendLine(@"\begin{document}");
        }
        using var iterator = rows.GetEnumerator();
        bool pending = iterator.MoveNext();
        for (int page = 1; page <= pageCount; page++)
        {
            token.ThrowIfCancellationRequested();
            if (page > 1) text.AppendLine(tex ? @"\newpage" : "\f");
            if (tex) text.AppendLine(@"\null\par");
            while (pending && iterator.Current.Page == page)
            {
                token.ThrowIfCancellationRequested();
                string[] fields = iterator.Current.Fields;
                if (!tex) text.AppendLine(string.Join('\t', fields));
                else if (fields.Length < 2) text.Append(Escape(fields.FirstOrDefault() ?? "")).AppendLine(@"\par");
                else
                {
                    text.Append(@"\begin{tabularx}{\linewidth}{").Append('X', fields.Length).AppendLine("}");
                    text.AppendJoin(" & ", fields.Select(Escape)).AppendLine(@" \\");
                    text.AppendLine(@"\end{tabularx}\par");
                }
                pending = iterator.MoveNext();
            }
        }
        if (tex) text.AppendLine(@"\end{document}");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>按字符转义输入，禁止报表内容成为命令、注释、宏参数或 TeX 的双上标字符转码。</summary>
    /// <param name="source">未受信任的单元格正文，不接受原始 TeX 片段。</param>
    /// <returns>可写入普通正文或表格列的字面文本。</returns>
    private static string Escape(string source)
    {
        StringBuilder text = new();
        foreach (char c in source)
        {
            switch (c)
            {
                case '\\': text.Append(@"\textbackslash{}"); break;
                case '~': text.Append(@"\textasciitilde{}"); break;
                case '^': text.Append(@"\textasciicircum{}"); break;
                case '{' or '}' or '&' or '#' or '$' or '%' or '_': text.Append('\\').Append(c); break;
                default: text.Append(char.IsControl(c) ? ' ' : c); break;
            }
        }
        return text.ToString();
    }
}

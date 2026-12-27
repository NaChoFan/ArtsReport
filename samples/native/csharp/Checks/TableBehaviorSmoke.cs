using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NativeSmokeTest.Interop;

namespace NativeSmokeTest.Checks;

/// <summary>通过真实C ABI验证独立标题轴及原生CanBreak高度分页语义，不调用打印。</summary>
internal static class TableBehaviorSmoke
{
    /// <summary>两种页序的四种轴组合及关闭自动纵向分页，检查实际HTML和PDF页结构。</summary>
    internal static void Verify(NativeReportLibrary native, string root, string outputDirectory)
    {
        string source = File.ReadAllText(Path.Combine(root, "samples", "fastreport", "advanced-native-table-axis-repeat.frx"));
        const string options = "{\"templateFileName\":\"behavior.frx\"}";
        foreach (string order in new[] { "AcrossThenDown", "DownThenAcross" })
        {
            foreach (bool rows in new[] { false, true })
            foreach (bool columns in new[] { false, true })
            {
                XDocument xml = XDocument.Parse(source);
                XElement table = xml.Descendants("TableObject").Single();
                table.SetAttributeValue("Layout", order); table.SetAttributeValue("RepeatRowHeaders", rows); table.SetAttributeValue("RepeatColumnHeaders", columns);
                string path = Path.Combine(outputDirectory, $"axis-{order}-{rows}-{columns}.html");
                native.RenderPreviewHtml(xml.ToString(), null, path, options);
                string html = File.ReadAllText(path);
                if (Regex.Matches(html, "<table").Count != 4 || Count(html, "H1") != (rows ? 2 : 1) * (columns ? 2 : 1)
                    || Count(html, "R1C1") != (rows ? 2 : 1) || Count(html, "H5") != (columns ? 2 : 1))
                    throw new InvalidOperationException("原生独立标题轴输出不符合两个开关各自的方向。");
            }
            foreach (bool forceBreak in new[] { false, true })
            {
                XDocument xml = XDocument.Parse(source);
                XElement table = xml.Descendants("TableObject").Single();
                table.SetAttributeValue("Layout", order); table.SetAttributeValue("CanBreak", false);
                if (forceBreak) table.Elements("TableRow").ElementAt(2).SetAttributeValue("PageBreak", true);
                string prefix = Path.Combine(outputDirectory, $"vertical-off-{order}-{forceBreak}");
                native.RenderPreviewHtml(xml.ToString(), null, prefix + ".html", options);
                int pages = forceBreak ? 4 : 2;
                string html = File.ReadAllText(prefix + ".html");
                if (Regex.Matches(html, "<table").Count != pages || Count(html, "R4C5") != 1)
                    throw new InvalidOperationException("原生CanBreak=false仍按页高拆行或忽略显式行换页。");
                native.ExportPdf(xml.ToString(), null, prefix + ".pdf", options);
                byte[] pdf = File.ReadAllBytes(prefix + ".pdf");
                if (!pdf.AsSpan().StartsWith("%PDF"u8) || Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count != pages)
                    throw new InvalidOperationException("原生关闭自动纵向分页后的PDF页结构不符。");
            }
        }
        Console.WriteLine("Native table independent axes + CanBreak=false/PageBreak both orders HTML/PDF: passed.");
    }

    private static int Count(string html, string text) => Regex.Matches(html, $">{Regex.Escape(text)}</").Count;
}

using ArtsReport.Tests.Compatibility.Fpx;
using System.Data;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.Scripting;

/// <summary>仅用虚构姓名和纯色色块验证两列图片、空行以及静态规则的拒绝边界。</summary>
public sealed class ImageCacheRuleTests
{
    /// <summary>按各自姓名和编号逐行命中。首次非空值优先，空姓名与不存在的键均不得沿用上一行。</summary>
    /// <returns>包含真实 PNG 像素和重复准备检查的任务。</returns>
    [Fact]
    public async Task BindsOnlyCurrentRowAndRebuildsOnPrepare()
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "colors.frx");
        using var data = Data();
        var icons = data.Tables["Icons"]!;
        string red = FpxPictureTests.Png();
        using SKBitmap block = new(8, 6);
        block.Erase(SKColors.Blue);
        using var blue = block.Encode(SKEncodedImageFormat.Png, 100);
        icons.Rows.Add(" 1 ", "");
        icons.Rows.Add(1, red);
        icons.Rows.Add("1", blue.ToArray());
        icons.Rows.Add("B", blue.ToArray());
        var rows = data.Tables["Items"]!;
        rows.Rows.Add("  ", 1, "乙乙", "b", false);
        rows.Rows.Add("丙丙", " B ", DBNull.Value, 1, true);
        report.RegisterData(data, "ds", true);
        var layout = await report.PrepareAsync();
        var components = layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).ToArray();
        var pictures = components.Where(c => c.Content is PictureLayoutContent).ToArray();
        var redUrl = "data:image/png;base64," + red;
        var blueUrl = "data:image/png;base64," + Convert.ToBase64String(blue.ToArray());
        Assert.Equal(new[] { redUrl, blueUrl, "", "", blueUrl, "" },
            pictures.Select(p => ((PictureLayoutContent)p.Content!).Source));
        Assert.Equal(new[] { true, true, false, false, true, false }, pictures.Select(p => p.IsVisible));
        Assert.Equal(new[] { true, false, true }, components.Where(c => c.SourceName == "Stroke").Select(c => c.IsVisible));
        Assert.Equal(PictureSourceKind.Base64, Assert.IsType<PictureLayoutContent>(pictures[0].Content).SourceKind);
        var result = await new PngReportExporter().RenderAsync(new RenderContext { LayoutDocument = layout });
        using var bitmap = SKBitmap.Decode(result.Content);
        Assert.True(bitmap.GetPixel(20, 15) is { Red: > 200, Blue: < 50 });
        Assert.True(bitmap.GetPixel(70, 15) is { Red: < 50, Blue: > 200 });
        icons.Clear();
        icons.Rows.Add(1, blueUrl);
        var next = await report.PrepareAsync();
        var first = next.Pages[0].Bands.SelectMany(b => b.Components).First(c => c.SourceName == "LeftIcon");
        Assert.Equal(blueUrl, Assert.IsType<PictureLayoutContent>(first.Content).Source);
        Assert.All(report.Document.Pages[0].Bands[0].Components.OfType<PictureObject>(), p => Assert.Empty(p.Source));
        Assert.False(report.AllowScriptExecution);
    }

    /// <summary>拒绝路径、网址、活动文档、伪造类型及损坏输入。无效非空值仍占用首条键，不能替换成后续图片。</summary>
    /// <param name="input">合成的无效图片值，不进行外部访问。</param>
    /// <returns>检查准备页来源与独立装饰线的任务。</returns>
    [Theory]
    [InlineData("C:/untrusted/block.png")]
    [InlineData("../block.png")]
    [InlineData(@"\\host\share\block.png")]
    [InlineData("https://invalid.example/block.png")]
    [InlineData("data:image/svg+xml;base64,PHN2Zy8+")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("data:image/jpeg;base64,")]
    public async Task RejectsUnsafeSourcesWithoutLosingRowRules(string input)
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "colors.frx");
        using var data = Data();
        string red = FpxPictureTests.Png();
        data.Tables["Icons"]!.Rows.Add(1, input.EndsWith(',') ? input + red : input);
        data.Tables["Icons"]!.Rows.Add(1, red);
        data.Tables["Icons"]!.Rows.Add("B", "");
        report.RegisterData(data, "ds", true);
        var row = (await report.PrepareAsync()).Pages[0].Bands.SelectMany(b => b.Components).ToArray();
        Assert.All(row.Where(c => c.Content is PictureLayoutContent), c =>
        {
            Assert.Empty(Assert.IsType<PictureLayoutContent>(c.Content).Source);
            Assert.False(c.IsVisible);
        });
        Assert.True(row.Single(c => c.SourceName == "Stroke").IsVisible);
    }

    /// <summary>任一订阅、字典列或完整语法不符合约定，整组图片都不能从内存表取值。</summary>
    /// <param name="original">受限声明或模板的关键片段。</param>
    /// <param name="replacement">使声明失效的片段。</param>
    /// <returns>验证两列图源均保持为空的任务。</returns>
    [Theory]
    [InlineData("BeforePrintEvent=\"LoadIcons\"", "BeforePrintEvent=\"Other\"")]
    [InlineData("BeforePrintEvent=\"RightPic\"", "BeforePrintEvent=\"LeftPic\"")]
    [InlineData("BeforePrintEvent=\"RightPic\"", "BeforePrintEvent=\"RightPic\" AfterDataEvent=\"Other\"")]
    [InlineData("Items.Id2", "Icons.Key")]
    [InlineData("Items.Name2", "Items.Unknown")]
    [InlineData("Name=\"Image\"", "Name=\"Image\" Enabled=\"false\"")]
    [InlineData("Name=\"Name2\"", "Name=\"Name2\" Enabled=\"false\"")]
    [InlineData("icons.Clear();", "icons.Clear(); Unknown();")]
    [InlineData("icons[key];", "icons[key]; Unknown();")]
    [InlineData("string key =", "string name =")]
    public async Task RequiresEntireDeclarationAndUniqueSubscriptions(string original, string replacement)
    {
        using var report = new Report();
        await report.LoadContentAsync(Template.Replace(original, replacement, StringComparison.Ordinal), "colors.frx");
        using var data = Data();
        data.Tables["Icons"]!.Rows.Add(1, FpxPictureTests.Png());
        data.Tables["Icons"]!.Rows.Add("B", FpxPictureTests.Png());
        report.RegisterData(data, "ds", true);
        var row = (await report.PrepareAsync()).Pages[0].Bands.SelectMany(b => b.Components);
        Assert.Equal(new[] { "", "" }, row.Select(c => c.Content).OfType<PictureLayoutContent>().Select(p => p.Source));
    }

    /// <summary>创建独立的内存明细与空色块表，首行两组姓名均为假名。</summary>
    /// <returns>调用方负责释放的数据集。</returns>
    private static DataSet Data()
    {
        var data = new DataSet();
        var rows = data.Tables.Add("Items");
        foreach (string name in new[] { "Name1", "Id1", "Name2", "Id2", "Mark" }) rows.Columns.Add(name, typeof(object));
        rows.Rows.Add("甲甲", " 1 ", "乙乙", "B", true);
        var icons = data.Tables.Add("Icons");
        icons.Columns.Add("Key", typeof(object));
        icons.Columns.Add("Image", typeof(object));
        return data;
    }

    /// <summary>为两个空图片框分别生成独立的只读语法样例，不执行其中的声明。</summary>
    /// <param name="method">订阅的方法名。</param>
    /// <param name="number">本行的一对姓名和编号列后缀。</param>
    /// <returns>只含指定字段和字典查询的声明文本。</returns>
    private static string Picture(string method, int number) => $$"""
        private void {{method}}(object sender, EventArgs e) {
            PictureObject box = sender as PictureObject;
            if (box == null) return;
            object raw = Report.GetColumnValue("Items.Name{{number}}");
            string name = (raw == null) ? "" : raw.ToString().Trim();
            if (name == "") { box.Visible = false; box.ImageLocation = ""; return; }
            box.Visible = true; box.ImageLocation = "";
            object id = Report.GetColumnValue("Items.Id{{number}}");
            string key = (id == null) ? "" : id.ToString().Trim();
            if (key != "" && icons.ContainsKey(key)) { box.ImageLocation = icons[key]; }
        }
        """;

    private static readonly string Template = $$"""
        <Report><ScriptText><![CDATA[
        namespace FastReport { public class ReportScript {
          private static Dictionary<string,string> icons = new Dictionary<string,string>();
          private void LoadIcons(object sender, EventArgs e) {
            if (icons.Count == 0) {
              DataSourceBase src = Report.GetDataSource("Icons"); src.Init();
              while (src.HasMoreRows) {
                object k = Report.GetColumnValue("Icons.Key");
                object v = Report.GetColumnValue("Icons.Image");
                string key = (k == null) ? "" : k.ToString().Trim();
                string value = (v == null) ? "" : v.ToString();
                if (key != "" && value != "" && !icons.ContainsKey(key)) { icons.Add(key, value); }
                src.Next();
              }
            }
          }
          {{Picture("LeftPic", 1)}}
          {{Picture("RightPic", 2)}}
          private void Reset(object sender, EventArgs e) { icons.Clear(); }
          private void MarkRow(object sender, EventArgs e) {
            Stroke.Visible = false;
            try {
              object raw = Report.GetColumnValue("Items.Mark");
              if (raw != null) {
                bool flag;
                if (bool.TryParse(raw.ToString(), out flag) && flag == true) { Stroke.Visible = true; }
              }
            } catch { Stroke.Visible = false; }
          }
        } }
        ]]></ScriptText>
        <Dictionary>
          <TableDataSource Name="Items" ReferenceName="ds.Items" Enabled="true">
            <Column Name="Name1"/><Column Name="Id1"/><Column Name="Name2"/><Column Name="Id2"/><Column Name="Mark"/>
          </TableDataSource>
          <TableDataSource Name="Icons" ReferenceName="ds.Icons" Enabled="true">
            <Column Name="Key"/><Column Name="Image"/>
          </TableDataSource>
        </Dictionary>
        <ReportPage Name="List" LeftMargin="0" TopMargin="0">
          <DataBand Name="Details" Height="40" DataSource="Items" BeforePrintEvent="LoadIcons">
            <PictureObject Name="LeftIcon" Width="40" Height="30" BeforePrintEvent="LeftPic"/>
            <PictureObject Name="RightIcon" Left="50" Width="40" Height="30" BeforePrintEvent="RightPic"/>
            <LineObject Name="Stroke" Width="90" Top="35" Visible="false" BeforePrintEvent="MarkRow"/>
          </DataBand>
        </ReportPage></Report>
        """;
}

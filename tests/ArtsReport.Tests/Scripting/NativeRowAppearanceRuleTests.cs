using System.Data;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Scripting.DisplayRules;

namespace ArtsReport.Tests.Scripting;

/// <summary>用合成的库存清单验证逐行外观，不编译脚本，不使用外部资源。</summary>
public sealed class NativeRowAppearanceRuleTests
{
    /// <summary>同一处理器可以给同一数据带的两个文字赋色，布尔标记独立控制线条。跨行不能遗留上一行的外观。</summary>
    [Fact]
    public async Task RowColorsAndLinesAreIndependentAndLeaveTheTemplateUnchanged()
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "stock.frx");
        using var data = new DataSet();
        var rows = data.Tables.Add("Items");
        rows.Columns.Add("Shade");
        rows.Columns.Add("Mark");
        rows.Rows.Add("1", "True");
        rows.Rows.Add("0", "1");
        rows.Rows.Add("bad", DBNull.Value);
        report.RegisterData(data, "ds", true);
        var layout = await report.PrepareAsync();
        var components = layout.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).ToArray();
        foreach (var name in new[] { "Item", "Price" })
        {
            var cells = components.Where(c => c.SourceName == name).ToArray();
            Assert.Equal(new[] { "#D3D3D3", "#000000", "#000000" }, cells.Select(c => c.Foreground));
            Assert.All(cells, c => Assert.True(c.IsVisible));
        }
        var lines = components.Where(c => c.SourceName == "Stroke").ToArray();
        Assert.Equal(new[] { true, false, false }, lines.Select(c => c.IsVisible));
        Assert.All(lines, c => Assert.Equal("#b22222", Assert.IsType<LineLayoutContent>(c.Content).Color, ignoreCase: true));
        var objects = report.Document.Pages.Single().Bands.Single().Components;
        Assert.False(objects.OfType<LineObject>().Single().IsVisible);
        Assert.All(objects.OfType<TextObject>(), t => Assert.NotEqual("#D3D3D3", t.Foreground));
    }

    /// <summary>整数解析与布尔解析不能互换。缺表时只使用事件的初始隐藏值，不能从当前表同名列借值。</summary>
    /// <param name="source">线条条件所声明的字段路径。</param>
    /// <param name="value">当前行提供的标量。</param>
    /// <param name="visible">装饰线是否应显示。</param>
    [Theory]
    [InlineData("Items.Mark", "1", true)]
    [InlineData("Items.Mark", "True", false)]
    [InlineData("Missing.Mark", "1", false)]
    public async Task IntegerRuleRequiresItsOwnSource(string source, string value, bool visible)
    {
        using var report = new Report();
        await report.LoadContentAsync(Template.Replace("Items.Mark", source, StringComparison.Ordinal)
            .Replace("bool show;", "int show = 0;", StringComparison.Ordinal)
            .Replace("bool.TryParse", "int.TryParse", StringComparison.Ordinal)
            .Replace("show == true", "show == 1", StringComparison.Ordinal), "stock.frx");
        var read = NativeRowAppearanceRules.Create(report.Document);
        Assert.NotNull(read);
        var line = report.Document.Pages.Single().Bands.Single().Components.OfType<LineObject>().Single();
        var context = new ReportExecutionContext
        {
            CurrentDataSourceName = "Items", CurrentRow = new ReportDataRow(new Dictionary<string, object?> { ["Mark"] = value }),
        };
        Assert.Equal(visible, read(line, context).LineVisible);
    }

    /// <summary>未声明的颜色、额外语句、非本行目标或禁用字段都不能接受部分事件。</summary>
    /// <param name="find">合成声明中待变更的片段。</param>
    /// <param name="replacement">不属于受限语法或不可读的替换片段。</param>
    [Theory]
    [InlineData("Color.LightGray", "Color.Blue")]
    [InlineData("Stroke.Visible = true;", "Stroke.Visible = true; Unknown();")]
    [InlineData("Price.TextColor", "Unknown.TextColor")]
    [InlineData("Items.Shade", "Items.NoSuchColumn")]
    public async Task InvalidDeclarationsRejectTheEntireRuleSet(string find, string replacement)
    {
        using var report = new Report();
        await report.LoadContentAsync(Template, "stock.frx");
        string script = report.Document.ScriptCode;
        Assert.NotNull(NativeRowAppearanceRules.Create(report.Document));
        report.Document.ScriptCode = script.Replace(find, replacement, StringComparison.Ordinal);
        Assert.Null(NativeRowAppearanceRules.Create(report.Document));
        report.Document.ScriptCode = script;
        report.Document.DataSources.Single().Fields.First(f => f.Name == "Shade").Enabled = false;
        Assert.Null(NativeRowAppearanceRules.Create(report.Document));
    }

    private const string Template = """
        <Report>
          <ScriptText><![CDATA[
          namespace FastReport { public class ReportScript {
            private void Tint(object sender, EventArgs e) {
              try {
                int n = 0;
                object raw = Report.GetColumnValue("Items.Shade");
                if (raw != null) { int.TryParse(raw.ToString(), out n); }
                if (n == 0) { Item.TextColor = Color.Black; Price.TextColor = Color.Black; }
                else if (n == 1) { Item.TextColor = Color.LightGray; Price.TextColor = Color.LightGray; }
                else { Item.TextColor = Color.Black; Price.TextColor = Color.Black; }
              } catch { Item.TextColor = Color.Black; }
            }
            private void MarkRow(object sender, EventArgs e) {
              Stroke.Visible = false;
              try {
                object flag = Report.GetColumnValue("Items.Mark");
                if (flag != null) {
                  bool show;
                  if (bool.TryParse(flag.ToString(), out show) && show == true) { Stroke.Visible = true; }
                }
              } catch { Stroke.Visible = false; }
            }
          } }
          ]]></ScriptText>
          <Dictionary><TableDataSource Name="Items" ReferenceName="ds.Items" Enabled="true">
            <Column Name="Shade" DataType="System.String"/><Column Name="Mark" DataType="System.String"/>
          </TableDataSource></Dictionary>
          <ReportPage Name="List"><DataBand Name="Details" Height="28" DataSource="Items">
            <TextObject Name="Item" Text="库存" Width="100" Height="20" BeforePrintEvent="Tint"/>
            <TextObject Name="Price" Text="单价" Left="100" Width="100" Height="20"/>
            <LineObject Name="Stroke" Width="200" Top="12" Border.Color="Firebrick" Visible="false" BeforePrintEvent="MarkRow"/>
          </DataBand></ReportPage>
        </Report>
        """;
}

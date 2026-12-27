using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility;

/// <summary>验证准备页中单元格浮动对象的身份、类型限制和快照版本，使用纯内存合成布局。</summary>
public sealed class FpxTableCellComponentTests
{
    /// <summary>同一组叶节点分别验证普通对象、容器、大纲及浮动对象的最低快照版本。</summary>
    /// <param name="floating">文本和复选框是否来自单元格。</param>
    /// <param name="nested">是否嵌套容器并同时生成大纲。</param>
    /// <param name="expectedVersion">该布局需要的最低协议版本。</param>
    /// <returns>写入后严格重开并校验标记、顺序及内容的任务。</returns>
    [Theory]
    [InlineData(false, false, "2")]
    [InlineData(false, true, "9")]
    [InlineData(true, false, "10")]
    [InlineData(true, true, "10")]
    public async Task RoundTripKeepsComponentOriginAndVersion(bool floating, bool nested, string expectedVersion)
    {
        List<LayoutComponent> items =
        [
            new() { ComponentKind = nameof(CheckBoxObject), SourceName = "Box", Bounds = new(2, 3, 4, 4),
                IsTableCellComponent = floating, Content = new CheckBoxLayoutContent { IsChecked = true } },
            new() { ComponentKind = nameof(TextObject), SourceName = "Label", Bounds = new(7, 3, 15, 4),
                IsTableCellComponent = floating, Content = new TextLayoutContent { Text = "选项" } },
            new() { ComponentKind = nameof(TextObject), SourceName = "Plain", Bounds = new(7, 9, 15, 4),
                Content = new TextLayoutContent { Text = "普通" } },
        ];
        var layout = Layout(nested ? [new LayoutComponent
        {
            ComponentKind = nameof(ContainerObject), SourceName = "Group", Bounds = new(3, 4, 60, 20),
            Content = new ContainerLayoutContent { Components = items },
        }] : items);
        if (nested) layout.Outlines.Add(new LayoutOutlineNode { Text = "目录" });

        using var stream = new MemoryStream();
        await new FpxPreparedLayoutWriter().WriteAsync(stream, layout, "合成布局");
        stream.Position = 0;
        var result = await new FpxPreparedLayoutReader().ReadAsync(stream);
        var root = result.Source.SourceXml.Root!;
        Assert.Equal(expectedVersion, (string?)root.Attribute("ArtsReport.SnapshotVersion"));
        Assert.Equal(floating ? 2 : 0, root.Descendants().Attributes("ArtsReport.TableCellComponent").Count());
        var components = result.Layout.Pages.Single().Bands.Single().Components;
        var leaves = nested ? Assert.Single(components).GetChildren() : components;
        Assert.Equal(new[] { floating, floating, false }, leaves.Select(item => item.IsTableCellComponent));
        Assert.True(Assert.IsType<CheckBoxLayoutContent>(leaves[0].Content).IsChecked);
        Assert.Equal("选项", Assert.IsType<TextLayoutContent>(leaves[1].Content).Text);
        Assert.Equal(7, leaves[1].Bounds.Left, 6);
    }

    /// <summary>版本校验必须先于容器、明细和交互版本的返回分支，显式假值也不能夹带。</summary>
    /// <param name="version">省略版本或指定旧版协议。</param>
    /// <returns>验证拒绝原因的任务。</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("2")]
    [InlineData("7")]
    [InlineData("8")]
    [InlineData("9")]
    public async Task RejectsMarkerBeforeVersionTen(string? version)
    {
        var error = await RejectAsync(version, "<TextObject ArtsReport.TableCellComponent='false'/>");
        Assert.Contains("版本10", error.Message);
    }

    /// <summary>新版本仍要拒绝非法布尔值和非叶对象上的标记。</summary>
    /// <param name="element">非法组件的最小 XML。</param>
    /// <returns>验证严格读入失败的任务。</returns>
    [Theory]
    [InlineData("<CheckBoxObject ArtsReport.TableCellComponent='1'/>")]
    [InlineData("<ContainerObject ArtsReport.Container='true' ArtsReport.TableCellComponent='true'/>")]
    public async Task RejectsInvalidMarker(string element)
    {
        var error = await RejectAsync("10", element);
        Assert.Contains(element.StartsWith("<CheckBoxObject", StringComparison.Ordinal) ? "布尔" : "浮动对象", error.Message);
    }

    /// <summary>外部构造的容器不能以浮动子对象身份写出，验证失败前不触碰目标流。</summary>
    /// <returns>检查写入拒绝及流长度的任务。</returns>
    [Fact]
    public async Task DoesNotPublishInvalidComponent()
    {
        var layout = Layout([new LayoutComponent
        {
            ComponentKind = nameof(ContainerObject), SourceName = "Group", Bounds = new(3, 4, 60, 20),
            Content = new ContainerLayoutContent(), IsTableCellComponent = true,
        }]);
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutWriter().WriteAsync(stream, layout, "合成布局"));
        Assert.Equal(0, stream.Length);
    }

    /// <summary>构造最小的准备页片段并确认正式读取器拒绝无效标记。</summary>
    /// <param name="version">快照版本，空值表示省略版本声明。</param>
    /// <param name="element">带待检属性的组件元素。</param>
    /// <returns>包含实际拒绝原因的异常。</returns>
    private static async Task<InvalidDataException> RejectAsync(string? version, string element)
    {
        string attribute = version is null ? "" : $"ArtsReport.SnapshotVersion='{version}'";
        string xml = $"<preparedreport {attribute}><pages><ReportPage><DataBand>{element}</DataBand></ReportPage></pages></preparedreport>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return await Assert.ThrowsAsync<InvalidDataException>(() => new FpxPreparedLayoutReader().ReadAsync(stream));
    }

    /// <summary>包装单页数据带，保持调用方指定的组件顺序和相对尺寸。</summary>
    /// <param name="components">本次要序列化的带内组件。</param>
    /// <returns>独立的合成准备文档。</returns>
    private static ReportLayoutDocument Layout(List<LayoutComponent> components) => new()
    {
        Pages = [new ReportLayoutPage
        {
            Width = 100, Height = 140, PageNumber = 1, LogicalPageNumber = 1,
            Bands = [new LayoutBand { Kind = ReportBandKind.Data, Bounds = new(0, 0, 80, 30), Components = components }],
        }],
    };
}

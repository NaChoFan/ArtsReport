using System.Buffers.Binary;
using System.Text;
using ArtsReport.Export.Common;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Output;

/// <summary>验证普通文字、容器和内联子报表混排时，文本、TeX 和 DBF 都按实际纸面坐标划分记录。</summary>
public sealed class NestedDocumentRowTests
{
    /// <summary>容器和子报表孩子的局部零点不可与带顶端合并。深层嵌套需按祖先累计位置与外部文字排序。</summary>
    /// <param name="format">共用报表行投影的数据输出格式。</param>
    /// <returns>检查各格式的行列结构和准备结果不可变性的任务。</returns>
    [Theory]
    [InlineData(RenderFormat.Txt)]
    [InlineData(RenderFormat.Tex)]
    [InlineData(RenderFormat.Dbf)]
    public async Task PhysicalRowsCombineSamePageCoordinatesOnly(RenderFormat format)
    {
        var leaf = Text("D", 0, 0);
        var excluded = Text("EXCLUDED", 0, 0);
        excluded.Exportable = false;
        var subreport = new LayoutComponent
        {
            Bounds = new(5, 25, 10, 10),
            Content = new SubreportLayoutContent
            {
                ExpandedComponents = [new()
                {
                    Bounds = new(3, 5, 5, 5), Content = new ContainerLayoutContent { Components = [leaf] },
                }],
            },
        };
        var box = new LayoutComponent
        {
            Bounds = new(20, 20, 10, 15),
            Content = new ContainerLayoutContent { Components = [Text("E", 5, 10), excluded, Text("B", 0, 0)] },
        };
        var context = Context(format, Text("C", 30, 20), box, subreport, Text("A", 0, 0));
        var renderer = ExtendedReportFormats.Create(format);
        var data = (await renderer.RenderAsync(context)).Content;
        if (format == RenderFormat.Dbf)
        {
            Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)));
            int start = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
            int stride = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(10));
            Assert.Equal(13, stride);
            Assert.Equal("A ", Encoding.ASCII.GetString(data, start + 11, 2));
            Assert.Equal("BC", Encoding.ASCII.GetString(data, start + stride + 11, 2));
            Assert.Equal("DE", Encoding.ASCII.GetString(data, start + 2 * stride + 11, 2));
        }
        else
        {
            string text = Encoding.UTF8.GetString(data).ReplaceLineEndings("\n");
            if (format == RenderFormat.Txt) Assert.Equal("A\nB\tC\nD\tE\n", text);
            else
            {
                Assert.Contains(@"A\par", text);
                Assert.Contains(@"B & C \\", text);
                Assert.Contains(@"D & E \\", text);
                Assert.DoesNotContain("EXCLUDED", text);
            }
        }
        Assert.Equal(new LayoutRectangle(0, 0, 5, 5), leaf.Bounds);
        Assert.Equal(new LayoutRectangle(5, 25, 10, 10), subreport.Bounds);
        Assert.Equal(new LayoutRectangle(20, 20, 10, 15), box.Bounds);
        Assert.Equal(data, (await renderer.RenderAsync(context)).Content);
    }

    /// <summary>局部偏移的浮点尾差不能拆开同一行。嵌套表格位于下一行时仍逐记录展开。</summary>
    /// <returns>验证实际纯文本行和列的任务。</returns>
    [Fact]
    public async Task NestedTablesKeepRowsAndFractionalCoordinatesDoNotSplitText()
    {
        var box = new LayoutComponent
        {
            Bounds = new(10, 0.1, 60, 40),
            Content = new SubreportLayoutContent
            {
                ExpandedComponents =
                [
                    Text("右", 5, 0.2),
                    new()
                    {
                        Bounds = new(0, 10, 50, 20),
                        Content = new TableLayoutContent
                        {
                            Rows =
                            [
                                new() { Cells = [new() { Text = "甲" }, new() { Text = "乙" }] },
                                new() { Cells = [new() { Text = "丙" }, new() { Text = "丁" }] },
                            ],
                        },
                    },
                ],
            },
        };
        var context = Context(RenderFormat.Txt, box, Text("左", 4, 0.3), Text("下一行", 0, 5));
        var result = await ExtendedReportFormats.Create(context.Format).RenderAsync(context);
        Assert.Equal("左\t右\n下一行\n甲\t乙\n丙\t丁\n", Encoding.UTF8.GetString(result.Content).ReplaceLineEndings("\n"));
    }

    /// <summary>创建位于纸面或父组件指定位置的固定文本，尺寸以毫米计。</summary>
    /// <param name="value">用于验证顺序的文字。</param>
    /// <param name="left">横向偏移。</param>
    /// <param name="top">纵向偏移。</param>
    /// <returns>不依赖业务数据的布局组件。</returns>
    private static LayoutComponent Text(string value, double left, double top) => new()
    {
        Bounds = new(left, top, 5, 5), Content = new TextLayoutContent { Text = value },
    };

    /// <summary>构造单页单带准备结果，避免通过更换模板或重跑布局掩盖导出问题。</summary>
    /// <param name="format">需要进行实际渲染的导出格式。</param>
    /// <param name="components">按原始声明次序传入的准备组件。</param>
    /// <returns>可重复执行的导出上下文。</returns>
    private static RenderContext Context(RenderFormat format, params LayoutComponent[] components) => new()
    {
        Format = format,
        LayoutDocument = new ReportLayoutDocument
        {
            Pages = [new() { PageNumber = 1, Width = 100, Height = 100, Bands = [new() { Components = [.. components] }] }],
        },
    };
}

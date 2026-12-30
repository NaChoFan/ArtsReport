using ArtsReport.Core;
using ArtsReport.Integration;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>核对运行期填充图片的 FRX 缺省值，仅解析模型，不执行模板事件。</summary>
public sealed class FrxLatePictureTests
{
    /// <summary>数据字段照片未写缩放方式时应等比居中完整展示。显式原尺寸、旧版伸缩和图片锚点均不得被覆盖。</summary>
    /// <param name="attributes">附加在同一字段绑定上的原生图片属性。</param>
    /// <param name="mode">导入后用于预览和打印的图像缩放方式。</param>
    /// <param name="alignment">图像在目标框中的预期对齐。</param>
    /// <returns>检查快速模板导入所用的缩放与对齐映射。</returns>
    [Theory]
    [InlineData("", PictureSizeMode.Contain, PictureImageAlign.Center_Center)]
    [InlineData("SizeMode='Normal'", PictureSizeMode.Normal, PictureImageAlign.None)]
    [InlineData("SizeMode='CenterImage'", PictureSizeMode.Normal, PictureImageAlign.Center_Center)]
    [InlineData("ImageAlign='Bottom_Right'", PictureSizeMode.Contain, PictureImageAlign.Bottom_Right)]
    [InlineData("Stretch='false'", PictureSizeMode.Normal, PictureImageAlign.None)]
    [InlineData("Stretch='true'", PictureSizeMode.Stretch, PictureImageAlign.None)]
    public async Task DataFieldPicturePreservesOriginalSizing(string attributes, PictureSizeMode mode, PictureImageAlign alignment)
    {
        using var report = new Report();
        await report.LoadContentAsync($"""
            <Report><ReportPage Name="Page"><DataBand Name="Detail" Height="100" DataSource="Employees">
              <PictureObject Name="Photo" Width="90" Height="95" DataColumn="Employees.Photo" {attributes}/>
            </DataBand></ReportPage></Report>
            """, "Employee.frx");
        var picture = Assert.IsType<PictureObject>(Assert.Single(Assert.Single(Assert.Single(report.Document.Pages).Bands).Components));
        Assert.Equal(mode, picture.SizeMode);
        Assert.Equal(alignment, picture.ImageAlign);
    }

    /// <summary>空框按原生方式居中缩放，显式原尺寸和指定位置均保留。</summary>
    /// <returns>检查导入结果的任务。</returns>
    [Fact]
    public async Task EmptyPictureRespectsExplicitGeometry()
    {
        using var report = new Report();
        await report.LoadContentAsync("""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Title" Height="100">
              <PictureObject Name="Default" Width="90" Height="40" BeforePrintEvent="Image"/>
              <PictureObject Name="Size" BeforePrintEvent="Image" SizeMode="Normal"/>
              <PictureObject Name="Align" BeforePrintEvent="Image" ImageAlign="Top_Right"/>
            </ReportTitleBand></ReportPage></Report>
            """, "Image.frx");
        var pictures = report.Document.Pages.Single().Bands.Single().Components.OfType<PictureObject>().ToArray();
        Assert.Equal(PictureSizeMode.Contain, pictures[0].SizeMode);
        Assert.Equal(PictureImageAlign.Center_Center, pictures[0].ImageAlign);
        Assert.Equal(PictureSizeMode.Normal, pictures[1].SizeMode);
        Assert.Equal(PictureImageAlign.Top_Right, pictures[2].ImageAlign);
    }
}

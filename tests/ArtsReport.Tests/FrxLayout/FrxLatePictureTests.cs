using ArtsReport.Core;
using ArtsReport.Integration;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>核对运行期填充图片的 FRX 缺省值，仅解析模型，不执行模板事件。</summary>
public sealed class FrxLatePictureTests
{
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

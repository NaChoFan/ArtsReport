using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace Demo.Examples.Components;

/// <summary>
/// 示例：使用代码组合多种常用组件绘制一张物流发货标签。
/// 覆盖组件：容器、圆角矩形、HTML 富文本、分格文本、虚线、邮政编码框、复选框与 Base64 嵌入图片。
/// </summary>
public static class ShippingLabel
{
    /// <summary>
    /// 从空白文档构建发货标签页面并渲染为 HTML，演示毫米坐标系与容器局部坐标的用法。
    /// </summary>
    /// <param name="trackingNumber">运单号字符串（逐字填入分格文本框，例如 <c>AR20261226</c>）。</param>
    /// <param name="postalCode">6 位邮政编码（例如 <c>200001</c>）。</param>
    /// <param name="freightPaid">复选框“运费已付”的勾选状态。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>发货标签的 HTML 字节数组。</returns>
    public static async Task<byte[]> DrawShippingLabelAsync(
        string trackingNumber = "AR20261226",
        string postalCode = "200001",
        bool freightPaid = true,
        CancellationToken cancellationToken = default)
    {
        // 第 1 步：创建空白报表，所有组件坐标和宽高统一以毫米（mm）为单位。
        using Report report = new();
        report.Clear();

        // 第 2 步：创建外层容器；容器内所有子组件的位置都以容器左上角为 (0, 0) 原点。
        var labelContainer = new ContainerObject
        {
            Name = "ShippingLabelContainer",
            Width = 175,
            Height = 95
        };

        // 圆角背景横幅
        labelContainer.Components.Add(new ShapeObject
        {
            Name = "BannerBackground",
            Kind = ShapeKind.RoundedRectangle,
            Width = 170,
            Height = 17,
            FillColor = "#DCEFF4",
            StrokeColor = "#28778E"
        });

        // HTML 富文本标题
        labelContainer.Components.Add(new RichTextObject
        {
            Name = "LabelTitle",
            Left = 5,
            Top = 4,
            Width = 135,
            Height = 10,
            IsHtml = true,
            Content = "<b>发货联</b>　上海仓 · <i>当日达</i>"
        });

        // 逐字分格运单号
        labelContainer.Components.Add(new CellularTextObject
        {
            Name = "TrackingCells",
            Text = trackingNumber,
            Top = 24,
            Width = 120,
            Height = 10,
            CellWidth = 10,
            CellHeight = 10
        });

        // 虚线撕裂分隔线
        labelContainer.Components.Add(new LineObject
        {
            Name = "TearOffLine",
            Top = 43,
            Width = 170,
            Height = 0,
            DashPattern = [4, 2]
        });

        // 邮政编码专用组件
        labelContainer.Components.Add(new ZipCodeObject
        {
            Name = "PostalCodeBox",
            Text = postalCode,
            Top = 53,
            Width = 85,
            Height = 20
        });

        // 复选框组件
        labelContainer.Components.Add(new CheckBoxObject
        {
            Name = "FreightPaidCheck",
            Text = "运费已付",
            IsChecked = freightPaid,
            Left = 95,
            Top = 55,
            Width = 55,
            Height = 9
        });

        // Base64 内嵌静态 PNG 标记图片（随模板保存，无需外部文件路径）
        labelContainer.Components.Add(new PictureObject
        {
            Name = "EmbeddedMark",
            Left = 152,
            Top = 52,
            Width = 15,
            Height = 15,
            SourceKind = PictureSourceKind.Base64,
            SizeMode = PictureSizeMode.Contain,
            Source = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="
        });

        // 第 3 步：将容器加入报表标题带并渲染输出。
        report.Document.Pages.Add(new ReportPage
        {
            Bands =
            [
                new ReportBand
                {
                    Name = "LabelBand",
                    Kind = ReportBandKind.ReportTitle,
                    Height = 100,
                    Components = [labelContainer]
                }
            ]
        });

        RenderResult result = await report.RenderAsync(RenderFormat.Html, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }
}

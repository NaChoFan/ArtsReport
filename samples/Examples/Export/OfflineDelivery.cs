using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Transport;

namespace Demo.Examples.Export;

/// <summary>
/// 示例：将生成的 PDF 报表依次通过文件系统、邮件附件与 Webhook 三种 <see cref="IReportTransport"/> 管线投递。
/// 适用场景：定时报表自动归档、邮件推送给财务负责人或回调通知下游业务系统。
/// </summary>
public static class OfflineDelivery
{
    /// <summary>
    /// 渲染一份发货单 PDF，离线演示文件系统落盘（随后自动清理）以及邮件/Webhook 委托回调日志。
    /// </summary>
    /// <param name="recipient">模拟邮件接收人地址（例如 <c>finance@example.invalid</c>）。</param>
    /// <param name="attachmentFileName">只传文件名，如 <c>order.pdf</c>，不能带目录。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>记录三种传输管线执行回执的纯文本 UTF-8 字节数组。</returns>
    /// <exception cref="ArgumentException">文件名为空或包含目录。</exception>
    public static async Task<byte[]> InspectDeliveryAsync(
        string recipient = "demo@example.invalid",
        string attachmentFileName = "order.pdf",
        CancellationToken cancellationToken = default)
    {
        // 写入和清理都限定在本次创建的临时目录，复制此方法时也保留检查。
        if (string.IsNullOrWhiteSpace(attachmentFileName) || attachmentFileName is "." or ".."
            || Path.GetFileName(attachmentFileName) != attachmentFileName)
        {
            throw new ArgumentException("请传入不带目录的附件文件名。", nameof(attachmentFileName));
        }

        // 第 1 步：加载模板并渲染待投递的 PDF 字节。
        string templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "sales.artsreport.json");
        using var report = await Report.FromFileAsync(templatePath, cancellationToken);

        report.SetParameter("Caption", "自动投递演示发货单");
        report.RegisterJsonData("Items", """[{"Name":"笔记本","Quantity":2,"Price":15,"Amount":30}]""");
        RenderResult pdfResult = await report.RenderAsync(RenderFormat.Pdf, cancellationToken).ConfigureAwait(false);

        var log = new StringBuilder();

        // 第 2 步：文件系统传输——在独立临时目录验证真实写入，读回字节数后立即清理临时目录。
        string tempDirectory = Directory.CreateTempSubdirectory("artsreport-delivery-").FullName;
        var fileTransport = new FileSystemReportTransport(tempDirectory);
        var fileContext = new ReportTransportContext
        {
            Target = tempDirectory,
            FileName = attachmentFileName
        };

        try
        {
            ReportTransportResult receipt = await fileTransport
                .SendAsync(pdfResult, fileContext, cancellationToken)
                .ConfigureAwait(false);

            long writtenLength = new FileInfo(receipt.Destination).Length;
            log.AppendLine($"[1/3 文件系统] 已写入临时目录，共 {writtenLength:N0} 字节（验证后已清理）。");
        }
        finally
        {
            string writtenPath = Path.Combine(tempDirectory, attachmentFileName);
            if (File.Exists(writtenPath))
            {
                File.Delete(writtenPath);
            }

            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory);
            }
        }

        // 第 3 步：邮件传输——生产环境替换为业务系统授权的 SMTP/邮件客户端，这里通过回调离线截取验证。
        var emailTransport = new EmailReportTransport((message, _) =>
        {
            string recipients = string.Join(", ", message.Recipients);
            log.AppendLine($"[2/3 邮件附件] 收件人：{recipients}，附件：{message.AttachmentFileName}（{message.AttachmentContent.Length:N0} 字节）。");
            return Task.CompletedTask;
        });

        await emailTransport.SendAsync(
            pdfResult,
            new ReportTransportContext
            {
                Recipient = recipient,
                Subject = "销售发货单自动推送",
                FileName = attachmentFileName
            },
            cancellationToken).ConfigureAwait(false);

        // 第 4 步：Webhook 传输——生产环境接入真实 HttpClient，这里离线截取请求方法与目标地址。
        var webhookTransport = new WebhookReportTransport((request, _) =>
        {
            log.AppendLine($"[3/3 模拟 Webhook] {request.Method} {request.RequestUri}（已携带 PDF 正文）。");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        await webhookTransport.SendAsync(
            pdfResult,
            new ReportTransportContext { Target = "https://example.invalid/orders" },
            cancellationToken).ConfigureAwait(false);

        return Encoding.UTF8.GetBytes(log.ToString());
    }
}

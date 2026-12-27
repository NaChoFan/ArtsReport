using ArtsReport.Core;
using ArtsReport.Viewer.Web;

namespace ArtsReport.Tests.Viewer;

/// <summary>验证交互查看器只接受宿主允许的完整参数路径，提交后重新布局并保留模板定义。</summary>
public sealed class WebViewerParameterFormTests
{
    /// <summary>验证同页提交、字段转义、运行值覆盖、类型转换和最终正文更新。</summary>
    /// <returns>参数提交前后的两份实际预览均完成核对后结束的任务。</returns>
    [Fact]
    public async Task PostBindsOnlySelectedParametersThenRendersTypedValues()
    {
        var report = CreateReport();
        var options = CreateOptions();
        var service = new WebReportPreviewService();
        var first = await service.PreviewAsync(report, options);
        Assert.Contains("<form method=\"post\"", first.Html);
        Assert.Contains("name=\"ar-param.Filter.Count\"", first.Html);
        Assert.Contains("数量&lt;份&gt;", first.Html);
        Assert.Contains("value=\"甲&amp;&quot;乙\"", first.Html);
        Assert.DoesNotContain("内部值", first.Html);
        Assert.DoesNotContain("ar-param.Secret", first.Html);
        Assert.Contains("份数=12", first.Html);

        options.ApplyParameterForm(report,
        [
            new("host-field", "无关宿主字段"),
            new("ar-param.Title", "<调账>"),
            new("ar-param.filter.count", "27"),
            new("ar-param.Date", "2026-12-26"),
        ]);
        var second = await service.PreviewAsync(report, options);
        Assert.Contains("份数=27", second.Html);
        Assert.Contains("value=\"&lt;调账&gt;\"", second.Html);
        Assert.Contains("value=\"2026-12-26\"", second.Html);
        Assert.Equal(27, Assert.IsType<int>(options.ExecutionContext.Parameters.Get("Filter.Count")));
        Assert.Equal(new DateOnly(2026, 12, 26), Assert.IsType<DateOnly>(options.ExecutionContext.Parameters.Get("Date")));
        Assert.Equal("内部值", options.ExecutionContext.Parameters.Get("Secret"));
        Assert.Equal("12", report.FindParameter("Filter.Count")!.DefaultValue);
    }

    /// <summary>检查授权外字段、重复字段、缺失字段和无效数值都会放弃整次提交，敏感值不进入异常。</summary>
    [Fact]
    public void FailedSubmissionDoesNotCommitAnyFields()
    {
        var report = CreateReport();
        var options = CreateOptions();
        KeyValuePair<string, string>[] valid =
        [
            new("ar-param.Title", "新标题"),
            new("ar-param.Filter.Count", "10"),
            new("ar-param.Date", ""),
        ];
        Assert.Throws<ArgumentException>(() => options.ApplyParameterForm(report, [.. valid, new("ar-param.Secret", "x")]));
        Assert.Throws<ArgumentException>(() => options.ApplyParameterForm(report, [.. valid, new("ar-param.TITLE", "x")]));
        Assert.Throws<ArgumentException>(() => options.ApplyParameterForm(report, valid[..2]));
        var error = Assert.Throws<FormatException>(() => options.ApplyParameterForm(report,
            [valid[0], new("ar-param.Filter.Count", "非法输入"), valid[2]]));
        Assert.DoesNotContain("非法输入", error.ToString());
        Assert.Equal("甲&\"乙", options.ExecutionContext.Parameters.Get("Title"));
        Assert.Equal(12, options.ExecutionContext.Parameters.Get("Filter.Count"));
        Assert.Equal("内部值", options.ExecutionContext.Parameters.Get("Secret"));

        options.ApplyParameterForm(report, valid);
        Assert.Null(options.ExecutionContext.Parameters.Get("Date"));
        options.EnableInteractiveToolbar = false;
        Assert.Throws<InvalidOperationException>(() => options.ApplyParameterForm(report, valid));
    }

    /// <summary>默认不显示表单，错误路径不降级为同名叶节点。</summary>
    /// <returns>默认和错误配置分别得到预期结果后结束的任务。</returns>
    [Fact]
    public async Task EmptyOrUnknownSelectionNeverExposesAllParameters()
    {
        var report = CreateReport();
        var service = new WebReportPreviewService();
        var options = new WebReportPreviewOptions { EnableInteractiveToolbar = true };
        var result = await service.PreviewAsync(report, options);
        Assert.DoesNotContain("<form", result.Html);
        Assert.DoesNotContain("内部值", result.Html);
        options.EditableParameterNames.Add("Count");
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewAsync(report, options));
    }

    /// <summary>创建包含可编辑业务参数和不应写入页面的内部值的报表。</summary>
    /// <returns>正文通过表达式展示子参数的整数值。</returns>
    private static ReportDocument CreateReport() => new()
    {
        Parameters =
        [
            new ReportParameter { Name = "Title", DefaultValue = "默认" },
            new ReportParameter
            {
                Name = "Filter",
                Parameters = [new ReportParameter { Name = "Count", DisplayName = "数量<份>", DataType = "Int32", DefaultValue = "12" }],
            },
            new ReportParameter { Name = "Date", DataType = "DateOnly?" },
            new ReportParameter { Name = "Secret", DefaultValue = "内部值" },
        ],
        Pages =
        [
            new ReportPage
            {
                Bands =
                [
                    new ReportBand
                    {
                        Kind = ReportBandKind.ReportTitle, Height = 20,
                        Components = [new TextObject { Width = 80, Height = 12, Expression = "Filter.Count" }],
                    },
                ],
            },
        ],
    };

    /// <summary>构造当前请求的显式允许列表、运行覆盖值和只读取参数的表达式回调。</summary>
    /// <returns>只暴露标题、明细数量和可空日期的独立选项。</returns>
    private static WebReportPreviewOptions CreateOptions()
    {
        var options = new WebReportPreviewOptions
        {
            EnableInteractiveToolbar = true,
            EditableParameterNames = { "Title", "FILTER.Count", "Date" },
            EvaluateExpression = (name, context) => $"份数={context.Parameters.Get(name)}",
        };
        options.ExecutionContext.Parameters = ReportParameterBag.FromDefinitions(CreateReport().Parameters);
        options.ExecutionContext.Parameters.Set("Title", "甲&\"乙");
        return options;
    }
}

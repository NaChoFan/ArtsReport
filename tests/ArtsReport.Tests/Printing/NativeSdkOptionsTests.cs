using System.Text.Json;
using ArtsReport.NativeSdk;
using ArtsReport.NativeSdk.Interop;

namespace ArtsReport.Tests.Printing;

/// <summary>验证C# SDK选项编码契约，不加载动态库或执行打印。</summary>
public sealed class NativeSdkOptionsTests
{
    /// <summary>调用方没有传选项时应使用原生空指针，避免把 JSON 字面量 null 当作选项对象。</summary>
    [Fact]
    public void AbsentOptionsRemainNullPointers()
    {
        Assert.Null(NativeOptionsJsonContext.Serialize((NativePrintOptions?)null));
        Assert.Null(NativeOptionsJsonContext.Serialize((NativeRenderOptions?)null));
    }

    /// <summary>缺省可空字段应省略，让原生强类型保持默认值，而不是写入不合法的null。</summary>
    [Fact]
    public void UnspecifiedOptionsDoNotEmitNull()
    {
        Assert.Equal("{}", NativeOptionsJsonContext.Serialize(new NativePrintOptions()));
        Assert.Equal("{}", NativeOptionsJsonContext.Serialize(new NativeRenderOptions()));
    }

    /// <summary>显式false/0必须传递，以便后端如实校验；null参数值仍保留其覆盖含义。</summary>
    [Fact]
    public void ExplicitValuesAndParametersRetainTheirMeaning()
    {
        var printOptions = new NativePrintOptions { Copies = 0, Duplex = false, PageRange = "1-3" };
        using JsonDocument print = JsonDocument.Parse(NativeOptionsJsonContext.Serialize(printOptions)!);
        Assert.Equal(0, print.RootElement.GetProperty("copies").GetInt32());
        Assert.False(print.RootElement.GetProperty("duplex").GetBoolean());
        Assert.Equal("1-3", print.RootElement.GetProperty("pageRange").GetString());

        var renderOptions = new NativeRenderOptions
        {
            TemplateFileName = "业务.frx",
            DataSourceName = "Items",
            Parameters = new() { ["Caption"] = "业务标题", ["Optional"] = null }
        };
        using JsonDocument render = JsonDocument.Parse(NativeOptionsJsonContext.Serialize(renderOptions)!);
        Assert.Equal("业务.frx", render.RootElement.GetProperty("templateFileName").GetString());
        Assert.Equal("Items", render.RootElement.GetProperty("dataSourceName").GetString());
        Assert.Equal("业务标题", render.RootElement.GetProperty("parameters").GetProperty("Caption").GetString());
        Assert.Equal(JsonValueKind.Null, render.RootElement.GetProperty("parameters").GetProperty("Optional").ValueKind);
    }
}

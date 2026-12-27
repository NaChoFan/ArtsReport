using System.Reflection;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>读取本次编译时绑定的设计器身份；不从宿主页面读取或硬编码历史版本。</summary>
internal static class DesignerBuildInfo
{
    /// <summary>当前程序集构建号，与编译时入口同源；缺失元数据应明确失败而非伪装成新版本。</summary>
    internal static string Version { get; } = typeof(DesignerBuildInfo).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(item => item.Key == "ArtsReportDesignerBuild").Value!;
}

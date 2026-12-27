using System.Buffers.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Layout;

namespace ArtsReport.Application;

/// <summary>限制服务端按编码渲染时的数据来源。业务请求提供最终行集，模板仅提供字段、关系与版式。</summary>
internal static class InlineReportData
{
    /// <summary>严格匹配全部启用的数据源，检查通过后仅在本次加载的文档上清除查询路径。</summary>
    /// <param name="report">本次请求私有的已解析模板。</param>
    /// <param name="sources">由调用方传入的 JSON 对象数组，名称不区分大小写。</param>
    /// <param name="options">本次数据服务的运行选项，绑定内联正文以阻止文件和网络取数。</param>
    /// <param name="token">每次检查行时响应取消。</param>
    /// <exception cref="ReportDataSourceException">行集名称缺失、重复、未启用或值不是对象数组。</exception>
    internal static void Bind(ReportDocument report, Dictionary<string, JsonElement> sources, ReportDataResolveOptions options, CancellationToken token)
    {
        var required = new Dictionary<string, ReportDataSource>(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataSource source in report.DataSources.Where(source => source.Enabled))
        {
            if (string.IsNullOrWhiteSpace(source.Name) || !required.TryAdd(source.Name, source))
                throw new ReportDataSourceException("模板内启用的数据源名称为空或重复。");
        }

        foreach ((string name, JsonElement rows) in sources)
        {
            token.ThrowIfCancellationRequested();
            if (!required.Remove(name, out ReportDataSource? source))
                throw new ReportDataSourceException($"数据源 {name} 未启用、不存在或重复。");
            if (rows.ValueKind != JsonValueKind.Array)
                throw new ReportDataSourceException($"数据源 {name} 必须是 JSON 数组。");
            foreach (JsonElement row in rows.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (row.ValueKind != JsonValueKind.Object)
                    throw new ReportDataSourceException($"数据源 {name} 的每一行必须是 JSON 对象。");
            }

            // 行集已经是查询结果，原 JSON 路径和 SQL 查询等不能再次执行。
            source.Query = null;
            options.InlineJsonSources.Add(source.Name, rows.GetRawText());
        }

        if (required.Count > 0)
            throw new ReportDataSourceException($"未传入数据源 {required.Keys.First()}，空表请显式传入 []。");
    }

    /// <summary>检查输出所用的全部已解析图片，包含内部子报表与容器中的图片。</summary>
    /// <param name="layout">本次准备结果，完成校验前不得传给输出器。</param>
    /// <param name="token">处理每个组件前响应取消。</param>
    internal static void CheckImages(ReportLayoutDocument layout, CancellationToken token)
    {
        foreach (LayoutComponent component in layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components))
            CheckComponent(component, token);
    }

    /// <summary>将内嵌图片固定为数据 URI，避免导出器把普通字符串当作文件名访问。</summary>
    /// <param name="component">当前布局节点，图片内容可能来自业务行或动态表达式。</param>
    /// <param name="token">取消子树检查。</param>
    /// <exception cref="ReportDataSourceException">图片引用外部文件、网络地址或无效的 Base64。</exception>
    private static void CheckComponent(LayoutComponent component, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch (component.Content)
        {
            case PictureLayoutContent picture when !string.IsNullOrEmpty(picture.Source):
                string source = picture.Source;
                int comma = source.IndexOf(',');
                if (comma < 0 && Base64.IsValid(source))
                    picture.Source = $"data:image/png;base64,{source}";
                else if (comma < 0 || !source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                    || !source.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                    || !Base64.IsValid(source.AsSpan(comma + 1)))
                    throw new ReportDataSourceException("服务端模板仅支持内嵌 Base64 图片。");
                break;
            case ContainerLayoutContent container:
                foreach (LayoutComponent child in container.Components) CheckComponent(child, token);
                break;
            case SubreportLayoutContent subreport:
                foreach (LayoutComponent child in subreport.ExpandedComponents) CheckComponent(child, token);
                break;
        }
    }
}

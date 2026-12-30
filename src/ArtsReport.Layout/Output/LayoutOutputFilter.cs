namespace ArtsReport.Layout.Output;

/// <summary>根据一次输出的用途裁剪准备结果。各分支按需复制，后续预览、打印和并发导出仍使用原快照。</summary>
internal sealed class LayoutOutputFilter
{
    private readonly RenderPurpose _purpose;
    private readonly bool _includeSignatureFields;
    private readonly CancellationToken _token;

    /// <summary>从一开始的打印副本序号。默认打印用途选取首份，预览和文件导出保留预览名。</summary>
    internal int CopyIndex { get; init; } = 1;

    /// <summary>本次输出中是否存在实际可打印、需要按份替换的文本。未打印的隐藏对象不会触发分份作业。</summary>
    internal bool HasNamedCopies { get; private set; }

    /// <summary>绑定单次输出用途，在遍历页面和容器时响应取消。</summary>
    /// <param name="purpose">本次预览、打印或文件导出。</param>
    /// <param name="token">调用方的取消令牌。</param>
    /// <param name="includeSignatureFields">仅供支持待签名域的导出器收集位置。</param>
    /// <exception cref="ArgumentOutOfRangeException">未知用途不能退回到允许全部内容的预览。</exception>
    internal LayoutOutputFilter(RenderPurpose purpose, CancellationToken token, bool includeSignatureFields = false)
    {
        if (!Enum.IsDefined(purpose)) throw new ArgumentOutOfRangeException(nameof(purpose), "未知报表输出用途。");
        _purpose = purpose;
        _includeSignatureFields = includeSignatureFields && purpose == RenderPurpose.Export;
        _token = token;
    }

    /// <summary>过滤页面内容和目录，不重排页码或删除空页，保留跨页目标。</summary>
    /// <param name="source">已经完成准备的原始快照。</param>
    /// <returns>按只读方式使用的输出视图。内容未变时复用原文档。</returns>
    internal ReportLayoutDocument Select(ReportLayoutDocument source)
    {
        _token.ThrowIfCancellationRequested();
        var pages = Filter(source.Pages, SelectPage);
        var outlines = Filter(source.Outlines, SelectOutline);
        if (pages == source.Pages && outlines == source.Outlines) return source;
        return new() { Pages = pages, Outlines = outlines };
    }

    /// <summary>保留物理纸张尺寸、逻辑页码和水印，仅替换受影响的带。</summary>
    /// <param name="page">准备页。</param>
    /// <returns>原页或带集合已裁剪的副本。</returns>
    private ReportLayoutPage SelectPage(ReportLayoutPage page)
    {
        var bands = Filter(page.Bands, SelectBand);
        return bands == page.Bands ? page : new()
        {
            PageNumber = page.PageNumber, LogicalPageNumber = page.LogicalPageNumber,
            ContinuationTop = page.ContinuationTop,
            Width = page.Width, Height = page.Height, Watermark = page.Watermark, Bands = bands,
        };
    }

    /// <summary>在带内剔除不允许输出的组件，保持后续带的物理位置不变。</summary>
    /// <param name="band">当前布局带。</param>
    /// <returns>原带或只替换组件集合的副本。</returns>
    private LayoutBand SelectBand(LayoutBand band)
    {
        var components = Filter(band.Components, SelectComponent);
        return components == band.Components ? band : new()
        {
            SourceName = band.SourceName, Kind = band.Kind, Bounds = band.Bounds, Components = components,
            Background = band.Background, BorderLines = band.BorderLines, BorderColor = band.BorderColor,
            BorderWidth = band.BorderWidth, BorderStyle = band.BorderStyle,
        };
    }

    /// <summary>先判断父组件。被排除的容器或子报表连同后代一起移除，媒体收集也无法访问这些内容。</summary>
    /// <param name="component">已经求值的组件，子项坐标相对于父项。</param>
    /// <returns>保留的组件或裁剪后的副本，空引用代表整棵子树被排除。</returns>
    private LayoutComponent? SelectComponent(LayoutComponent component)
    {
        if (!component.IsVisible || !Allows(component.Printable, component.Exportable)) return null;
        if (!_includeSignatureFields && component.ComponentKind == nameof(Core.DigitalSignatureObject)) return null;
        switch (component.Content)
        {
            case TextLayoutContent { NeedsCopyName: true } text when _purpose == RenderPurpose.Print:
                HasNamedCopies = true;
                return component.CopyAt(component.Bounds, text.ForCopy(CopyIndex));
            case ContainerLayoutContent container:
                var children = Filter(container.Components, SelectComponent);
                return children == container.Components ? component
                    : component.CopyAt(component.Bounds, new ContainerLayoutContent { Components = children });
            case SubreportLayoutContent subreport:
                var expanded = Filter(subreport.ExpandedComponents, SelectComponent);
                // 已成功展开的子报表若整组被过滤，仍保留父框和链接。空的子报表内容会触发各格式的缺模板诊断，
                // 不能因此把原本没有显示的模板路径或数据源名称写入文件。
                if (expanded.Count == 0 && subreport.ExpandedComponents.Count != 0)
                    return component.CopyAt(component.Bounds, new ContainerLayoutContent());
                return expanded == subreport.ExpandedComponents ? component
                    : component.CopyAt(component.Bounds, new SubreportLayoutContent
                    {
                        TemplateReference = subreport.TemplateReference, DataSourceName = subreport.DataSourceName,
                        DiagnosticMessage = subreport.DiagnosticMessage, ExpandedComponents = expanded,
                    });
            default:
                return component;
        }
    }

    /// <summary>大纲与正文采用相同的输出限制，避免目录泄漏已隐藏的标题。</summary>
    /// <param name="node">页面或组件生成的大纲项。</param>
    /// <returns>当前用途允许的目录分支，禁止时为空。</returns>
    private LayoutOutlineNode? SelectOutline(LayoutOutlineNode node)
    {
        if (!Allows(node.Printable, node.Exportable)) return null;
        var children = Filter(node.Children, SelectOutline);
        return children == node.Children ? node : new()
        {
            Text = node.Text, Top = node.Top, PageNumber = node.PageNumber, Bookmark = node.Bookmark,
            Printable = node.Printable, Exportable = node.Exportable, Children = children,
        };
    }

    /// <summary>预览遵循可见性，实体打印与文件导出各自独立。</summary>
    /// <param name="printable">是否允许送往打印机。</param>
    /// <param name="exportable">是否允许写入导出文件。</param>
    /// <returns>当前用途对应的开关值。</returns>
    private bool Allows(bool printable, bool exportable) => _purpose switch
    {
        RenderPurpose.Print => printable,
        RenderPurpose.Export => exportable,
        _ => true,
    };

    /// <summary>只在首个被移除或替换的元素处复制列表前缀。常见的全部可用报表复用原集合。</summary>
    /// <typeparam name="T">准备布局中的引用类型。</typeparam>
    /// <param name="source">本层按绘制顺序排列的节点。</param>
    /// <param name="select">返回自身、修改后的节点或空引用。</param>
    /// <returns>保留原顺序的只读视图。</returns>
    private List<T> Filter<T>(List<T> source, Func<T, T?> select) where T : class
    {
        List<T>? result = null;
        for (int i = 0; i < source.Count; i++)
        {
            _token.ThrowIfCancellationRequested();
            T? item = select(source[i]);
            if (result is null && !ReferenceEquals(item, source[i])) result = source.GetRange(0, i);
            if (item is not null) result?.Add(item);
        }
        return result ?? source;
    }
}

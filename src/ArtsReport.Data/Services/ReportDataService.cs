using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供报表数据源解析的统一入口。
/// </summary>
public sealed class ReportDataService
{
    private readonly IReadOnlyList<IReportDataSourceResolver> _resolvers;

    /// <summary>
    /// 初始化 <see cref="ReportDataService"/> 类的新实例，并注册默认数据源解析器。
    /// </summary>
    public ReportDataService()
        : this([
            new ObjectDataSourceResolver(),
            new JsonDataSourceResolver(),
            new SqlDataSourceResolver(),
            new CsvDataSourceResolver(),
            new XmlDataSourceResolver(),
            new RestDataSourceResolver(),
        ])
    {
    }

    /// <summary>
    /// 初始化 <see cref="ReportDataService"/> 类的新实例。
    /// </summary>
    /// <param name="resolvers">数据源解析器集合。</param>
    public ReportDataService(IEnumerable<IReportDataSourceResolver> resolvers)
    {
        _resolvers = resolvers.ToArray();

        if (_resolvers.Count == 0)
        {
            throw new ArgumentException("至少需要注册一个数据源解析器。", nameof(resolvers));
        }
    }

    /// <summary>
    /// 解析报表中的全部数据源。
    /// </summary>
    /// <param name="report">报表文档。</param>
    /// <param name="options">数据源解析选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>包含数据表的报表运行上下文。</returns>
    public async Task<ReportExecutionContext> ResolveAsync(ReportDocument report, ReportDataResolveOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReportDataResolveOptions effectiveOptions = options ?? new ReportDataResolveOptions();
        ReportBindingValidator.ValidateOptions(report, effectiveOptions, cancellationToken);
        // 默认值与宿主覆盖必须同时交给布局和数据解析器；复制选项避免修改宿主复用的参数袋。
        ReportParameterBag parameters;
        try { parameters = ReportParameterBag.FromDefinitions(report.Parameters); }
        catch (FormatException)
        {
            // 只包围核心默认值解析：预览/导出沿既有数据错误通道提示，不放宽其他阶段的异常捕获。
            throw new ReportDataSourceException("参数默认值不符合声明类型、固定格式或范围，请修正参数定义后重新准备。");
        }
        foreach (string name in effectiveOptions.Parameters.Names) parameters.Set(name, effectiveOptions.Parameters.Get(name));
        ReportExecutionContext context = new() { Parameters = parameters };

        // 所有启用源先检查显式双绑定，再建立本次组计划；注册对象不保存执行结果。
        ReportDataSource[] sources = report.DataSources.Where(item => item.Enabled)
            .Select(item => ResolveRuntimeDefinition(item, effectiveOptions)).ToArray();
        ObjectDataBatchScope batches = new(report.DataSources, effectiveOptions, report.DataRelations);
        batches.Validate(parameters, cancellationToken);

        foreach (ReportDataSource dataSource in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (batches.TryGetBatch(dataSource.Name, out IReportObjectDataBatch? batch))
            {
                var batchTable = await batches.ResolveAsync(batch, dataSource.Name, parameters, cancellationToken).ConfigureAwait(false);
                ReportBindingValidator.ValidateRows(report, dataSource, batchTable, effectiveOptions, cancellationToken);
                context.SetTable(batchTable);
                continue;
            }
            ReportDataConnection? connection = dataSource.Kind is ReportDataSourceKind.Sql or ReportDataSourceKind.Rest
                ? report.DataConnections.FirstOrDefault(item => string.Equals(item.Name, dataSource.ConnectionName, StringComparison.OrdinalIgnoreCase))
                : null;
            if (connection is { Enabled: false })
                throw new ReportDataSourceException($"数据源 {dataSource.Name} 引用的连接 {connection.Name} 已禁用。");
            // 每个数据源独立合成配置，不能让上一连接的超时泄漏到下一连接。
            ReportDataResolveOptions sourceOptions = new()
            {
                BindingMode = effectiveOptions.BindingMode,
                Parameters = parameters,
                HostParameters = effectiveOptions.Parameters,
                ObjectSources = effectiveOptions.ObjectSources,
                InlineJsonSources = effectiveOptions.InlineJsonSources,
                InlineCsvSources = effectiveOptions.InlineCsvSources,
                InlineXmlSources = effectiveOptions.InlineXmlSources,
                SendRestRequest = effectiveOptions.SendRestRequest,
                HttpClient = effectiveOptions.HttpClient,
                RestBaseAddress = effectiveOptions.RestBaseAddress ?? (dataSource.Kind == ReportDataSourceKind.Rest ? connection?.ConnectionString : null),
                CreateDbConnection = effectiveOptions.CreateDbConnection,
                EvaluateParameterExpression = effectiveOptions.EvaluateParameterExpression,
                CommandTimeout = effectiveOptions.CommandTimeout ?? connection?.CommandTimeout,
                ConnectionProvider = effectiveOptions.ConnectionProvider ?? connection?.Provider,
            };
            IReportDataSourceResolver resolver = ResolveResolver(dataSource);
            ReportDataTable table = await resolver.ResolveAsync(dataSource, sourceOptions, cancellationToken).ConfigureAwait(false);
            ReportBindingValidator.ValidateRows(report, dataSource, table, effectiveOptions, cancellationToken);
            context.SetTable(table);
        }

        return context;
    }

    /// <summary>显式宿主绑定优先，跨种类时只创建本次有效定义，避免查询模板SQL或改写可保存模型。</summary>
    private static ReportDataSource ResolveRuntimeDefinition(ReportDataSource source, ReportDataResolveOptions options)
    {
        bool json = options.InlineJsonSources.ContainsKey(source.Name);
        bool objects = options.ObjectSources.ContainsKey(source.Name);
        bool csv = options.InlineCsvSources.ContainsKey(source.Name);
        bool xml = options.InlineXmlSources.ContainsKey(source.Name);
        int bindingCount = (json ? 1 : 0) + (objects ? 1 : 0) + (csv ? 1 : 0) + (xml ? 1 : 0);
        if (bindingCount > 1) throw new ReportDataSourceException($"数据源 {source.Name} 同时注册了多种运行时数据绑定，请仅保留一种。");
        if (bindingCount == 0) return source;
        ReportDataSourceKind kind = json ? ReportDataSourceKind.Json
            : objects ? ReportDataSourceKind.Object
            : csv ? ReportDataSourceKind.Csv
            : ReportDataSourceKind.Xml;
        if (source.Kind == kind) return source;
        // 跨种类的Query可能是SQL，不能把它当作JSON/CSV/XML查询；也不复制原文件路径或连接凭据。
        return new ReportDataSource
        {
            Name = source.Name, Alias = source.Alias, ReferenceName = source.ReferenceName,
            Enabled = source.Enabled, Kind = kind, Fields = source.Fields,
        };
    }

    private IReportDataSourceResolver ResolveResolver(ReportDataSource dataSource)
    {
        return _resolvers.FirstOrDefault(resolver => resolver.CanResolve(dataSource))
            ?? throw new ReportDataSourceException($"暂不支持 {dataSource.Kind} 数据源。");
    }
}

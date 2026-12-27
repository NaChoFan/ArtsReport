using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供 .NET 对象数据源解析能力。
/// </summary>
/// <remarks>无动态代码宿主支持已知标量Value、字段字典/ReportDataRow/显式投影。历史反射入口供普通JIT使用，不保证裁剪后未知业务类型成员仍存在。</remarks>
public sealed partial class ObjectDataSourceResolver : IReportDataSourceResolver
{
    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Object;
    }

    /// <inheritdoc />
    public Task<ReportDataTable> ResolveAsync(ReportDataSource dataSource, ReportDataResolveOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!options.ObjectSources.TryGetValue(dataSource.Name, out object? source))
        {
            throw new ReportDataSourceException($"未找到名为 {dataSource.Name} 的对象数据源。");
        }

        if (source is IReportObjectDataBatch)
            throw new ReportDataSourceException("对象批次必须通过ReportDataService解析，不能当作普通业务对象反射。");
        ReportFieldBindings fields = ReportFieldBindings.Create(dataSource, cancellationToken);
        ObjectFieldPathReader paths = new(dataSource.Name, fields.Paths);
        IEnumerable<object?> rows = NormalizeRows(source);
        ReportDataTable table = new(dataSource.Name, rows.Select(item =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return paths.Apply(item, CreateRow(item), cancellationToken);
        }));

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(table);
    }

    private static IEnumerable<object?> NormalizeRows(object? source)
    {
        if (source is null)
        {
            return [];
        }

        if (source is string)
        {
            return [source];
        }

        if (source is IEnumerable enumerable)
        {
            return enumerable.Cast<object?>();
        }

        return [source];
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The reflection fallback is guarded by RuntimeFeature.IsDynamicCodeSupported and removed in Native AOT. AOT callers use dictionaries, ReportDataRow, or explicit typed projections.")]
    private static ReportDataRow CreateRow(object? item)
    {
        if (item is null)
        {
            return new ReportDataRow();
        }

        if (TryCreateStructuredRow(item, out ReportDataRow? row)) return row!;

        // 简单类型列表按Value列绑定，不能反射字符串Length或DateTime实现属性；AOT无需为未知业务类型保留成员。
        if (ObjectScalarValue.IsScalar(item.GetType())) return new(new Dictionary<string, object?> { ["Value"] = item });

        // AOT无法为未知业务程序集自动保留属性；明确要求字段映射，不能静默返回一行空字段。
        if (!RuntimeFeature.IsDynamicCodeSupported)
            throw new ReportDataSourceException("Native AOT/无动态代码宿主的对象数据源仅支持已知标量Value、字段字典、ReportDataRow或ReportDataResolveOptions.SetObjectSource显式投影；不支持反射未知业务对象。");

        return CreateReflectedRow(item);
    }

    /// <summary>根行与嵌套路径共用无反射结构化读取，独立复制宿主字段并统一拒绝非字符串/大小写歧义键。</summary>
    private static bool TryCreateStructuredRow(object item, out ReportDataRow? row)
    {
        if (item is ReportDataRow dataRow)
        {
            row = new(dataRow.FieldNames.ToDictionary(name => name, dataRow.Get, StringComparer.OrdinalIgnoreCase));
            return true;
        }
        IEnumerable<KeyValuePair<string, object?>>? fields = item switch
        {
            IDictionary<string, object?> dictionary => dictionary,
            IReadOnlyDictionary<string, object?> readOnly => readOnly,
            _ => null,
        };
        if (fields is not null)
        {
            Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
                if (!values.TryAdd(field.Key, field.Value)) throw new ReportDataSourceException("对象字段字典必须使用唯一且无大小写歧义的字符串键。");
            row = new(values); return true;
        }
        if (item is IDictionary untyped)
        {
            Dictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry field in untyped)
                if (field.Key is not string name || !values.TryAdd(name, field.Value)) throw new ReportDataSourceException("对象字段字典必须使用唯一且无大小写歧义的字符串键。");
            row = new(values); return true;
        }
        row = null; return false;
    }

    /// <summary>仅供动态代码宿主使用的历史反射入口；AOT必须走显式字段投影，不能把此标注扩散到解析器公共入口。</summary>
    [RequiresUnreferencedCode("反射对象数据源要求保留业务类型公开属性；裁剪/AOT宿主请使用显式字段投影。")]
    private static ReportDataRow CreateReflectedRow(object item)
    {
        Dictionary<string, object?> values = ObjectRowProperties.GetReadable(item.GetType())
            .ToDictionary(property => property.Name, property => property.GetValue(item), StringComparer.OrdinalIgnoreCase);

        return new ReportDataRow(values);
    }
}

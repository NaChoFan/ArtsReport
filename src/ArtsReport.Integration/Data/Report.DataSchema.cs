using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    /// <summary>显式注册设计期字段架构，适用于空JSON、字典与AOT投影；不读取业务行或反射业务类型。</summary>
    /// <param name="name">模板内部数据源名称，不按Alias或注册域猜测绑定；须先加载模板。</param>
    /// <param name="fields">宿主明确提供的字段元数据。整批验证并复制后才补入，已有同名定义保持不变。</param>
    /// <returns>当前模板中的数据源，供宿主显式启用并用其Name注册JSON或投影数据。</returns>
    /// <remarks>
    /// 新源默认禁用；不会修改现有Source/Query/连接/注册数据/准备快照或参数，不把运行时记录写进模板。
    /// 该方法是本产品的显式架构入口，不声明为FastReport同签名方法。修改已有类型/表达式应明确编辑模板。
    /// </remarks>
    public ReportDataSource RegisterDataSchema(string name, IEnumerable<ReportDataField> fields)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(fields);
        ReportDocument document = Document;
        if (name != name.Trim()) throw new ArgumentException("数据源内部名称不能带首尾空白。", nameof(name));

        // 不边枚举边提交：调用方元数据序列若在末尾失败，原模板和全部运行绑定仍须保持。
        List<ReportDataField> candidates = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataField field in fields)
        {
            ArgumentNullException.ThrowIfNull(field);
            if (string.IsNullOrWhiteSpace(field.Name) || field.Name != field.Name.Trim())
                throw new ArgumentException("字段内部名称不能为空或带首尾空白。", nameof(fields));
            if (!names.Add(field.Name)) throw new ArgumentException("显式架构包含大小写重复的字段名，请为不同路径使用唯一内部名称。", nameof(fields));
            if (string.IsNullOrWhiteSpace(field.DataType)) throw new ArgumentException("字段类型名称不能为空。", nameof(fields));
            candidates.Add(CopySchemaField(field));
        }

        ReportDataSource[] matches = document.DataSources.Where(source => string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1) throw new ArgumentException("模板存在重复内部源名，无法唯一注册字段架构。", nameof(name));
        ReportDataSource? target = matches.SingleOrDefault();
        if (document.DataSources.Any(source => !ReferenceEquals(source, target) && string.Equals(source.Alias, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("内部源名与其他源显示别名冲突，请先修正模板；不会按别名误绑定。", nameof(name));
        target ??= new() { Name = name, ReferenceName = name, Kind = ReportDataSourceKind.Object, Enabled = false };
        var existingNames = target.Fields.Select(field => field.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ReportDataField[] missing = candidates.Where(field => !existingNames.Contains(field.Name)).ToArray();

        // 架构只是字典增补，不退役ADO/对象图或覆盖宿主的数据提供者；后续仍走唯一运行时注册入口。
        if (!document.DataSources.Contains(target)) document.DataSources.Add(target);
        target.Fields.AddRange(missing);
        return target;
    }

    /// <summary>复制全部标量元数据，调用方后续修改或复用字段对象不能悄悄改写已注册模板。</summary>
    private static ReportDataField CopySchemaField(ReportDataField field) => new()
    {
        Name = field.Name, Alias = field.Alias, DisplayName = field.DisplayName, DataType = field.DataType,
        Enabled = field.Enabled, ReferenceName = field.ReferenceName, Path = field.Path, Expression = field.Expression,
    };
}

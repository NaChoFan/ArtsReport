using System.Data;
using ArtsReport.Core;

namespace ArtsReport.Integration;

public partial class Report
{
    // 每个模板源只保留一个当前ADO表所有者；覆盖时失效，避免同一源永久同时属于新旧两张表。
    // 同一宿主表仍可显式绑定多个域；单独关系注册只有在当前文档恰好一个匹配时才允许。
    private readonly Dictionary<ReportDataSource, (DataTable Table, string Name, string Reference)> _registeredTables =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>旧桌面宿主在取行时按字段类型转换数据库空值，普通产品入口仍保留 null。</summary>
    internal bool ConvertDataSetNulls { get; set; }

    /// <summary>使用默认 Data 域注册数据集。新表默认禁用，启用的整表可供设计器 F5 预览。</summary>
    public void RegisterData(DataSet data) => RegisterData(data, "Data", false);

    /// <summary>使用默认 Data 域注册数据集，true 启用本次注册的全部表，供设计器拖放和 F5 预览。</summary>
    public void RegisterData(DataSet data, bool enableAllTables) => RegisterData(data, "Data", enableAllTables);

    /// <summary>以指定域注册数据集，按“域名.表名”绑定。启用的整表可供设计器 F5 预览。</summary>
    public void RegisterData(DataSet data, string name) => RegisterData(data, name, false);

    /// <summary>先验证整组表与关系再提交；新增字段字典不含行数据，已有禁用状态仅在enableAllTables=true时改变。</summary>
    /// <param name="data">宿主持有的数据集，在打开设计器时读取当前未删除行。</param>
    /// <param name="name">表和关系的注册域。</param>
    /// <param name="enableAllTables">是否启用本次注册的全部表，便于在空白模板上直接拖放字段。</param>
    /// <remarks>全部启用源都有已注册整表时，桌面设计器默认使用启用列的临时快照。可用
    /// <see cref="ClearDesignerPreviewData"/> 关闭本次自动传入，或通过 <see cref="SetDesignerPreviewDataAsync"/> 提供脱敏样本。</remarks>
    public void RegisterData(DataSet data, string name, bool enableAllTables)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(data); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _ = Document;
        DataTable[] tables = data.Tables.Cast<DataTable>().ToArray();
        if (tables.Select(table => table.TableName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != tables.Length)
            throw new ArgumentException("DataSet包含大小写或命名空间歧义的表名，请分域单独注册。");
        List<ReportDataSource> candidates = [.. Document.DataSources];
        Dictionary<DataTable, ReportDataSource> targets = new(ReferenceEqualityComparer.Instance);
        foreach (DataTable table in tables)
        {
            ValidateColumns(table.Columns);
            ReportDataSource source = ResolveRegisteredSource(name + "." + table.TableName, table.TableName, candidates);
            if (targets.Values.Contains(source)) throw new ArgumentException("数据集中多个表映射到同一模板源，请修正ReferenceName。");
            targets.Add(table, source);
            if (!candidates.Contains(source)) candidates.Add(source);
        }
        var relations = data.Relations.Cast<DataRelation>().Select(relation => BuildRelation(relation, name + "." + relation.RelationName,
            targets[relation.ParentTable], targets[relation.ChildTable])).ToArray();
        if (relations.Select(relation => relation.ReferenceName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != relations.Length)
            throw new ArgumentException("数据关系引用名存在大小写歧义，请修正后注册。");
        // 先对整组引用身份预检；不能等表已绑定/启用后才发现最后一个关系有歧义。
        foreach (ReportDataRelation relation in relations) _ = ResolveRegisteredRelation(relation.ReferenceName);
        foreach (DataTable table in tables)
        {
            ReportDataSource source = targets[table]; ApplyTableRegistration(table, source, name + "." + table.TableName);
            if (enableAllTables) source.Enabled = true;
        }
        foreach (ReportDataRelation relation in relations) ApplyRelation(relation);
    }

    /// <summary>按稳定引用名注册关系，父子表须先在当前文档中唯一注册；旧空引用名按Name兼容，已有关系保留名称/启用状态。</summary>
    public void RegisterData(DataRelation data, string name)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(data); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ApplyRelation(BuildRelation(data, name, FindRegisteredTable(data.ParentTable), FindRegisteredTable(data.ChildTable)));
    }

    private static ReportDataSource ResolveRegisteredSource(string reference, string tableName, IEnumerable<ReportDataSource> candidates)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        ReportDataSource[] all = candidates.ToArray();
        ReportDataSource[] exact = all.Where(source => string.Equals(source.ReferenceName, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length > 1) throw new ArgumentException("模板存在重复的ReferenceName，无法唯一注册数据表。");
        if (exact.Length == 1) return exact[0];
        string fallback = reference.StartsWith("Data.", StringComparison.OrdinalIgnoreCase) ? reference[5..] : reference;
        ReportDataSource[] compatible = all.Where(source => string.IsNullOrWhiteSpace(source.ReferenceName) &&
            (string.Equals(source.Name, fallback, StringComparison.OrdinalIgnoreCase) || string.Equals(source.Alias, fallback, StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(source.ReferenceName) && string.Equals(source.Name, tableName, StringComparison.OrdinalIgnoreCase)))).ToArray();
        if (compatible.Length > 1) throw new ArgumentException("模板源映射存在歧义，请明确设置ReferenceName。");
        if (compatible.Length == 1) return compatible[0];
        string desired = reference.Contains('.') ? tableName : reference;
        if (string.IsNullOrWhiteSpace(desired)) desired = reference[(reference.LastIndexOf('.') + 1)..];
        ArgumentException.ThrowIfNullOrWhiteSpace(desired);
        string unique = desired;
        for (int index = 2; all.Any(source => string.Equals(source.Name, unique, StringComparison.OrdinalIgnoreCase) || string.Equals(source.Alias, unique, StringComparison.OrdinalIgnoreCase)); index++) unique = desired + index;
        return new() { Name = unique, Alias = unique, ReferenceName = reference, Kind = ReportDataSourceKind.Object, Enabled = false };
    }

    private void ApplyTableRegistration(DataTable table, ReportDataSource source, string reference)
    {
        ApplyTableSchema(table, source, reference);
        RegisterData(source.Name, table.Rows.Cast<DataRow>().Where(row => row.RowState != DataRowState.Deleted),
            row => ProjectColumns(table.Columns, column => ReadTableValue(source, row, column)));
        _registeredTables[source] = (table, source.Name, reference);
        unchecked { _designerPreviewVersion++; }
    }

    /// <summary>业务准备和设计器快照共用旧桌面宿主的空值规则，不改写宿主行。</summary>
    private object ReadTableValue(ReportDataSource source, DataRow row, DataColumn column)
    {
        object value = row[column];
        if (value is not DBNull || !ConvertDataSetNulls) return value;
        // 空列常由宿主推断为 object，优先使用 FRX 的明确类型。
        string? type = source.Fields.FirstOrDefault(field =>
            string.Equals(field.Name, column.ColumnName, StringComparison.OrdinalIgnoreCase))?.DataType;
        return ReportColumnValueConverter.Convert(null, type, true)
            ?? ReportColumnValueConverter.Convert(null, column.DataType.FullName, true) ?? DBNull.Value;
    }

    private void ApplyTableSchema(DataTable table, ReportDataSource source, string reference)
    {
        if (!Document.DataSources.Contains(source)) Document.DataSources.Add(source);
        source.ReferenceName = reference;
        foreach (DataColumn column in table.Columns)
            if (!source.Fields.Any(field => string.Equals(field.Name, column.ColumnName, StringComparison.OrdinalIgnoreCase)))
                source.Fields.Add(new() { Name = column.ColumnName, DataType = column.DataType.FullName ?? column.DataType.Name });
    }

    private ReportDataSource FindRegisteredTable(DataTable table)
    {
        ReportDataSource[] matches = _registeredTables.Where(pair => ReferenceEquals(pair.Value.Table, table) && Document.DataSources.Contains(pair.Key))
            .Select(pair => pair.Key).ToArray();
        return matches.Length == 1 ? matches[0] : throw new ArgumentException("关系父子表须先在当前文档中唯一注册。");
    }

    /// <summary>新运行绑定被接受后撤销该内部源名的旧ADO表身份；不清除其他注册域，也不改关系声明或准备快照。</summary>
    private void RetireTableBinding(string sourceName)
    {
        RetireGraphBinding(sourceName);
        RemoveTableIdentity(sourceName);
    }

    /// <summary>仅撤销ADO所有者，不触发图退役；图整组提交用它避免把自己刚写入的新图再次退役。</summary>
    private void RemoveTableIdentity(string sourceName)
    {
        foreach (var pair in _registeredTables.Where(item => string.Equals(item.Value.Name, sourceName, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            _registeredTables.Remove(pair.Key);
            unchecked { _designerPreviewVersion++; }
        }
    }

    private static ReportDataRelation BuildRelation(DataRelation relation, string name, ReportDataSource parent, ReportDataSource child)
    {
        if (relation.ParentColumns.Concat(relation.ChildColumns).Any(column => column.ColumnName.Contains(',')))
            throw new ArgumentException("当前关系模型不支持关联列名包含逗号，请使用明确无歧义的列名。");
        return new() { Name = name, ReferenceName = name, ParentDataSourceName = parent.Name, ChildDataSourceName = child.Name,
            ParentColumns = string.Join(',', relation.ParentColumns.Select(column => column.ColumnName)),
            ChildColumns = string.Join(',', relation.ChildColumns.Select(column => column.ColumnName)), Enabled = false };
    }

    private void ApplyRelation(ReportDataRelation relation)
    {
        ReportDataRelation? existing = ResolveRegisteredRelation(relation.ReferenceName);
        if (existing is null)
        {
            string desired = relation.Name;
            for (int index = 2; Document.DataRelations.Any(item => string.Equals(item.Name, relation.Name, StringComparison.OrdinalIgnoreCase)); index++)
                relation.Name = desired + index;
            Document.DataRelations.Add(relation);
        }
        else
        {
            existing.ReferenceName = relation.ReferenceName;
            existing.ParentDataSourceName = relation.ParentDataSourceName; existing.ChildDataSourceName = relation.ChildDataSourceName;
            existing.ParentColumns = relation.ParentColumns; existing.ChildColumns = relation.ChildColumns;
        }
    }

    private ReportDataRelation? ResolveRegisteredRelation(string reference)
        => ResolveRegisteredRelation(Document, reference);

    /// <summary>当前注册与待加载模板共用关系身份解析，预检新文档不触碰旧文档。</summary>
    private static ReportDataRelation? ResolveRegisteredRelation(ReportDocument document, string reference)
    {
        // 与数据源一致：引用名优先；已属于别的注册域的同名关系绝不能被抢占。
        ReportDataRelation[] matches = document.DataRelations.Where(item => string.Equals(item.ReferenceName, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
            matches = document.DataRelations.Where(item => string.IsNullOrWhiteSpace(item.ReferenceName) && string.Equals(item.Name, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1 || matches.Length == 1 && document.DataRelations.Any(item => !ReferenceEquals(item, matches[0]) &&
            string.Equals(item.Name, matches[0].Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("模板关系引用名或内部名称不唯一，无法安全注册。");
        return matches.Length == 1 ? matches[0] : null;
    }
}

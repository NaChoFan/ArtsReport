using System.Collections;
using System.Data;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Serialization;

namespace ArtsReport.Integration;

/// <summary>业务接入常用读写、参数和表数据入口，所有便捷方法委托既有模板/数据服务。</summary>
public partial class Report
{
    /// <summary>从调用方流当前位置加载，成功才替换文档；不关闭输入流，显式文件名可用于不可定位流。</summary>
    public Task LoadAsync(Stream stream, string? fileName = null, CancellationToken cancellationToken = default)
        => LoadAsync(stream, fileName, new ReportLoadOptions { RejectUnsupportedContent = true }, cancellationToken);

    /// <summary>按显式严格选项从当前位置加载，不关闭或回卷调用方流；不可定位流须指定格式或文件名。令牌为必填，避免旧三参数default调用产生重载歧义。</summary>
    public async Task LoadAsync(Stream stream, string? fileName, ReportLoadOptions options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(stream); ValidateRuntimeLoadOptions(options);
        cancellationToken.ThrowIfCancellationRequested();
        ReplaceDocument(await _templates.LoadAsync(stream, fileName, options, cancellationToken).ConfigureAwait(false), options.LoadedFormat);
    }

    /// <summary>完整序列化后经同目录临时文件替换目标，格式失败/预取消不截断旧模板；成功后记录FileName供设计器继续保存；宿主仍须完成权限及版本检查。</summary>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string destination=Path.GetFullPath(path);
        bool createOnly = _createOnSave && string.Equals(destination, _templateFilePath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        await SaveTemplateFileAsync(destination, createOnly, cancellationToken).ConfigureAwait(false);
        _templateFilePath = destination;
        _createOnSave = false;
    }

    /// <summary>程序保存和设计器保存共用同目录原子提交，首次新建不覆盖其他会话已经写入的文件。</summary>
    /// <param name="destination">已经规范化的绝对目标路径。</param>
    /// <param name="createOnly">仅在显式保存新建草稿时补齐目录并要求独占创建。</param>
    /// <param name="cancellationToken">提交前取消，不修改目标文件。</param>
    /// <returns>完整文件提交成功时完成的任务。</returns>
    private async Task SaveTemplateFileAsync(string destination, bool createOnly, CancellationToken cancellationToken)
    {
        using MemoryStream content = new();
        await SaveAsync(content, Path.GetFileName(destination), cancellationToken).ConfigureAwait(false);
        if (createOnly) Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await WriteFileAtomicallyAsync(destination, content.ToArray(), cancellationToken,
            createOnly ? static (temporary, target) => File.Move(temporary, target) : null).ConfigureAwait(false);
    }

    /// <summary>从当前流位置写模板，不关闭或自动清空调用方流；文件名决定JSON/XML/FRX。</summary>
    public Task SaveAsync(Stream stream, string? fileName = null, CancellationToken cancellationToken = default)
    { ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(stream); cancellationToken.ThrowIfCancellationRequested(); return _templates.SaveAsync(stream, fileName, Document, cancellationToken: cancellationToken); }

    /// <summary>从UTF8正文/Base64（可单成员Gzip）加载，省略格式自动识别JSON/XML/FRX；默认64MiB解码/解压上限，不执行脚本，失败保留旧实例。</summary>
    public Task LoadFromStringAsync(string content, string? fileName = null, CancellationToken cancellationToken = default)
        => LoadFromStringAsync(content, fileName, new ReportLoadOptions { RejectUnsupportedContent = true }, cancellationToken);

    /// <summary>按显式严格选项加载UTF8正文/Base64/单成员Gzip，共用原解码限额与FRX迁移管线；不下载地址、不读文件，失败保留旧文档。令牌必填以兼容旧三参数default调用。</summary>
    public async Task LoadFromStringAsync(string content, string? fileName, ReportLoadOptions options, CancellationToken cancellationToken)
    {
        ThrowIfDisposed(); ValidateRuntimeLoadOptions(options); cancellationToken.ThrowIfCancellationRequested();
        ReplaceDocument(await _templates.LoadFromStringAsync(content, fileName, options, cancellationToken).ConfigureAwait(false), options.LoadedFormat);
    }

    /// <summary>显式指定字符串解码/解压上限，须大于0；不降低FRX严格导入策略，不接收下载地址或任意路径。</summary>
    public Task LoadFromStringAsync(string content, string? fileName, int maximumTemplateBytes, CancellationToken cancellationToken)
        => LoadFromStringAsync(content, fileName, new ReportLoadOptions { RejectUnsupportedContent = true, MaximumStringTemplateBytes = maximumTemplateBytes }, cancellationToken);

    /// <summary>序列化正式模板为Base64供数据库/接口传输；默认内部JSON，FRX/XML须明确格式，不保存运行覆盖/执行授权，不执行脚本。</summary>
    public async Task<string> SaveToStringBase64Async(string fileName = "report.artsreport.json", CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed(); cancellationToken.ThrowIfCancellationRequested();
        using MemoryStream output = new();
        await SaveAsync(output, fileName, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToBase64String(output.GetBuffer(), 0, checked((int)output.Length));
    }

    /// <summary>导出模板字符串，不保存业务运行数据或参数覆盖，也不写磁盘。</summary>
    public Task<string> SaveToStringAsync(string fileName = "report.artsreport.json", CancellationToken cancellationToken = default)
        => SaveContentAsync(fileName, cancellationToken);

    /// <summary>按完整参数路径忽略大小写返回原定义，未知返回null；产品类型不是FastReport.Parameter。</summary>
    public ReportParameter? GetParameter(string name)
    { ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name); return Document.FindParameter(name); }

    /// <summary>读取运行时参数覆盖并保留原类型及显式null；否则按声明类型解析模板默认值，未知参数返回null。</summary>
    /// <exception cref="FormatException">无运行覆盖时，所读参数的默认值不符合声明类型或固定格式；不返回非法原文。</exception>
    public object? GetParameterValue(string name)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_preparationCancellation is null) SyncScriptParameters();
        if ((_preparationCancellation is not null || _idleScriptInvocation) && _scriptContext?.Parameters.TryGet(name, out object? activeValue) == true) return activeValue;
        if (_data.Parameters.TryGet(name, out object? value)) return value;
        // 只解析本次所读定义，不缓存到运行覆盖；之后编辑默认值或类型必须立即可见。
        ReportParameter? parameter = Document.FindParameter(name);
        return parameter is null ? null : ReportParameterDefaultValue.Parse(parameter);
    }

    /// <summary>按完整路径设置参数，未知路径补齐父子定义；父节点和子节点各自可有值，运行覆盖不写模板默认值。</summary>
    public void SetParameterValue(string name, object? value)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ReportParameterTree.GetOrAdd(Document.Parameters, name);
        SetParameter(name, value);
    }

    /// <summary>优先按别名、其次按内部名返回数据源定义；重复别名明确拒绝。可显式修改Enabled，注册不会自动启用禁用源。</summary>
    public ReportDataSource? GetDataSource(string name)
    {
        ThrowIfDisposed(); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ReportDataSource[] aliases = Document.DataSources.Where(source => string.Equals(source.Alias, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (aliases.Length > 1) throw new InvalidOperationException("数据源别名不唯一，请修正模板后重试。");
        return aliases.Length == 1 ? aliases[0] : Document.FindDataSource(name);
    }

    /// <summary>注册 DataTable 当前行，业务准备直接读取表，设计器打开时可自动生成 F5 临时快照。DBNull 转 null。</summary>
    public void RegisterData(DataTable data, string name)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(data); ValidateColumns(data.Columns);
        ReportDataSource source = ResolveRegisteredSource(name, data.TableName, Document.DataSources);
        ApplyTableRegistration(data, source, name);
    }

    /// <summary>注册DataView，尊重其排序/过滤/RowStateFilter及行版本，不将底层整表重新注册。</summary>
    public void RegisterData(DataView data, string name)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(data);
        DataTable table = data.Table ?? throw new ArgumentException("DataView未关联数据表。", nameof(data));
        ValidateColumns(table.Columns);
        ReportDataSource source = ResolveRegisteredSource(name, table.TableName, Document.DataSources);
        ApplyTableSchema(table, source, name);
        RegisterData(source.Name, data.Cast<DataRowView>(), row => ProjectColumns(table.Columns, column => row[column.ColumnName]));
    }

    /// <summary>注册宿主业务序列并按JIT泛型行类型补平面字段字典；不枚举/读取getter，新源默认禁用，已有源保持状态和查询。AOT使用字典或显式投影。</summary>
    public void RegisterData(IEnumerable data, string name)
    {
        ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(data); ArgumentException.ThrowIfNullOrWhiteSpace(name);
        IReadOnlyList<ReportDataField> fields = ObjectDataSchema.DiscoverFields(data);
        // 旧入口按内部名绑定；不能因已有ReferenceName属于某域而另建一个源、漏退役旧表身份。
        ReportDataSource[] exact = Document.DataSources.Where(source => string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length > 1) throw new ArgumentException("模板存在重复内部数据源名称，无法唯一注册业务对象。", nameof(name));
        ReportDataSource target = exact.Length == 1 ? exact[0] : ResolveRegisteredSource(name, name[(name.LastIndexOf('.') + 1)..], Document.DataSources);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Name);
        // 所有可预检错误先于提交；字段只增补，已有别名/计算表达式/显式类型不能被反射推断覆盖。
        ReportDataField[] missing = fields.Where(field => !target.Fields.Any(existing => string.Equals(existing.Name, field.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (!Document.DataSources.Contains(target)) Document.DataSources.Add(target);
        if (string.IsNullOrWhiteSpace(target.ReferenceName)) target.ReferenceName = name;
        target.Fields.AddRange(missing);
        _data.ObjectSources[target.Name] = data; _data.InlineJsonSources.Remove(target.Name); RetireTableBinding(target.Name);
    }

    private static void ValidateColumns(DataColumnCollection columns)
    {
        if (columns.Cast<DataColumn>().Select(column => column.ColumnName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Count)
            throw new ArgumentException("DataTable包含大小写歧义的字段名称，无法映射报表字段。");
    }

    private static IDictionary<string, object?> ProjectColumns(DataColumnCollection columns, Func<DataColumn, object> read)
        => columns.Cast<DataColumn>().ToDictionary(column => column.ColumnName,
            column => { object value = read(column); return value is DBNull ? null : value; }, StringComparer.OrdinalIgnoreCase);
}

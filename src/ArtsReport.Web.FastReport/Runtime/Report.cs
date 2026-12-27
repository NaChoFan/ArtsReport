using System.Data;
using System.Xml;
using System.Xml.Linq;
using FastReport.Export.Image;
using ArtsReport.Web.Protocol;
using ArtsReport.Web.Runtime;

namespace FastReport;

/// <summary>面向旧 WebReport 二次封装的单次请求门面，模板和准备结果均不跨请求共享。</summary>
public sealed class Report
{
    private XDocument? _xml;
    private DataSet? _data;
    private string _name = "Data";
    private readonly Dictionary<string, object?> _parameters = new();
    private EngineOutput? _prepared;

    /// <summary>数据库空值投影为 null，显示规则由原模板决定。</summary>
    public bool ConvertNulls { get; set; } = true;
    /// <summary>当前数据字典的刷新策略。</summary>
    public ReportDictionary Dictionary { get; private set; } = new();
    /// <summary>提供当前支持的可编辑文本对象。</summary>
    public IEnumerable<object> AllObjects => _xml?.Descendants("TextObject").Select(element => new TextObject(element)) ?? Enumerable.Empty<object>();

    /// <summary>从宿主授权的本地路径读取 FRX，禁用外部实体，成功后清除旧状态。</summary>
    public void Load(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64 << 20 });
        _xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        _data = null;
        _parameters.Clear();
        Dictionary = new();
        _prepared = null;
    }

    /// <summary>注册一组业务表，按域名和表名生成 FRX 引用。数据集由调用者持有。</summary>
    public void RegisterData(DataSet data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("注册域不能为空。", nameof(name));
        _data = data;
        _name = name;
        _prepared = null;
    }

    /// <summary>设置运行时参数，不把本次值写回模板。</summary>
    public void SetParameterValue(string name, object? value)
    {
        _parameters[name] = value;
        _prepared = null;
    }

    /// <summary>转换成可跨 CLR 传输的快照。只枚举当前有效行，不序列化表连接或外部资源。</summary>
    internal EngineInput Snapshot(string operation)
    {
        var input = new EngineInput
        {
            Operation = operation, Template = _xml?.ToString(SaveOptions.DisableFormatting) ?? "",
            Name = _name, RefreshSchema = Dictionary.Refresh, Parameters = new(_parameters),
            Fonts = new(FontManager.Substitutions)
        };
        if (_data is null) return input;
        foreach (DataTable table in _data.Tables)
        {
            input.Tables.Add(table.TableName, new TableInput
            {
                Columns = table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToArray(),
                Rows = table.Rows.Cast<DataRow>().Where(r => r.RowState != DataRowState.Deleted)
                    .Select(r => r.ItemArray.Select(value => value == DBNull.Value ? null : value).ToArray()).ToArray()
            });
        }
        return input;
    }

    /// <summary>同步兼容旧控制器，失败不复用上一次结果。</summary>
    public bool Prepare()
    {
        _prepared = null;
        _prepared = EngineClient.ExecuteAsync(Snapshot("prepare")).GetAwaiter().GetResult();
        return true;
    }

    /// <summary>读取本次准备结果，调用方必须先 Prepare。</summary>
    internal EngineOutput Prepared => _prepared ?? throw new InvalidOperationException("请先准备报表。");

    /// <summary>写出连续 PNG，不关闭调用方的流。</summary>
    public void Export(ImageExport export, Stream destination) => export.Write(Prepared, destination);
    /// <summary>按页生成文件，成功路径由导出对象登记。</summary>
    public void Export(ImageExport export, string path) => export.Write(Prepared, path);
}

using System.Collections;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Serialization;

/// <summary>以旧XmlSerializer为独立对照，约束静态编解码的原有Wire格式，而非仅自读自写。</summary>
public sealed class StaticXmlCodecParityTests
{
    /// <summary>遍历所有现有标志组合，验证空格词法与None/All别名，而不是只测默认左上锚定。</summary>
    [Fact]
    public async Task AllFlagCombinationsMatchLegacy()
    {
        for (int mask = 0; mask < 16; mask++)
        {
            TextObject component = new() { Anchor = (ReportAnchorStyles)mask, BorderLines = (ReportBorderLines)mask };
            ReportDocument report = new() { Pages = [new() { Bands = [new() { Components = [component] }] }] };
            string xml = LegacyWrite(report); Equivalent(xml, await StaticWrite(report));
            using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
            ReportDocument restored = await new XmlReportTemplateSerializer().ReadAsync(input, new());
            Equivalent(xml, LegacyWrite(restored));
        }
    }

    /// <summary>循环容器应明确拒绝，不能因从反射切换为静态递归而导致进程栈溢出。</summary>
    [Fact]
    public async Task CyclesAreRejectedButSharedNodesAreAllowed()
    {
        ContainerObject container = new(); container.Components.Add(container);
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Components = [container] }] }] };
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => StaticWrite(report));
        Assert.Contains("循环引用", error.Message, StringComparison.Ordinal);
        container.Components.Clear(); TextObject shared = new(); container.Components.Add(shared); container.Components.Add(shared);
        Equivalent(LegacyWrite(report), await StaticWrite(report));
    }

    /// <summary>异常必须保留XML行列和属性上下文，方便定位模板数据而非只有通用格式错误。</summary>
    [Fact]
    public async Task InvalidScalarHasPropertyAndLineLocation()
    {
        const string xml = "<ReportDocument>\n<Pages><ReportPage><Bands><ReportBand><Height>bad</Height></ReportBand></Bands></ReportPage></Pages></ReportDocument>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        ReportTemplateSerializationException error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new XmlReportTemplateSerializer().ReadAsync(input, new()));
        Assert.Contains("Height", error.Message, StringComparison.Ordinal);
        Assert.Contains("行2", error.Message, StringComparison.Ordinal);
    }

    /// <summary>所有已声明组件及其嵌套策略都参加互读，不能因Native AOT删掉Kind、可空策略或内嵌集合。</summary>
    [Fact]
    public async Task EveryComponentAndNestedPolicyUsesLegacyWireFormat()
    {
        ReportDocument report = new();
        Populate(report, 0, []);
        report.Pages = [new ReportPage { Bands = [new ReportBand { Components = typeof(ReportComponent).GetCustomAttributes<XmlIncludeAttribute>()
            .Select(include => { var value = (ReportComponent)Activator.CreateInstance(include.Type!)!; Populate(value, 0, []); return value; }).ToList() }] }];
        string legacy = LegacyWrite(report);
        string generated = await StaticWrite(report);
        Equivalent(legacy, generated);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(legacy));
        ReportDocument restored = await new XmlReportTemplateSerializer().ReadAsync(input, new());
        Equivalent(legacy, LegacyWrite(restored));
        using StringReader text = new(generated);
        using XmlReader reader = XmlReader.Create(text, new XmlReaderSettings { IgnoreWhitespace = false });
        ReportDocument oldRead = (ReportDocument)new XmlSerializer(typeof(ReportDocument)).Deserialize(reader)!;
        Equivalent(legacy, LegacyWrite(oldRead));
    }

    /// <summary>显式空、空白、null和Nullable的XML表示不能因换序列化实现而互相混淆。</summary>
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("  ")] [InlineData("\t\r\n中\r文\n")]
    public async Task NullAndWhitespaceMatchLegacy(string? value)
    {
        TableObject table = new() { HeaderRowCount = null, Columns = [new() { PageBreak = true, KeepColumns = 2 }],
            Rows = [new() { MaxHeight = null, PageBreak = true, KeepRows = 2, Cells = [new() { Text = value!, CanBreak = false }] }] };
        ReportBand band = new() { Components = [table] };
        ReportDocument report = new() { Description = value, Parameters = [new() { Name = "V", DefaultValue = value }],
            Pages = [new() { Bands = [band] }] };
        string legacy = LegacyWrite(report);
        Equivalent(legacy, await StaticWrite(report));
    }

    /// <summary>可空的对象项与具体派生文本的xsi:type须保留，不把它们改成新的私有XML格式。</summary>
    [Fact]
    public async Task NullableCollectionItemsAndDerivedTextMatchLegacy()
    {
        ReportBand band = new() { Components = [null!, new CellularTextObject { Text = "逐格" }] };
        ReportDocument report = new() { Pages = [null!, new() { Bands = [band] }] };
        Equivalent(LegacyWrite(report), await StaticWrite(report));
    }

    private static async Task<string> StaticWrite(ReportDocument report)
    {
        using MemoryStream stream = new(); await new XmlReportTemplateSerializer().WriteAsync(report, stream, new());
        return Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF');
    }
    private static string LegacyWrite(ReportDocument report)
    {
        using MemoryStream stream = new();
        using (XmlWriter writer = XmlWriter.Create(stream, new() { Indent = true, NewLineHandling = NewLineHandling.Entitize })) new XmlSerializer(typeof(ReportDocument)).Serialize(writer, report);
        return Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF');
    }
    private static XElement Normalize(string xml)
    {
        XElement root = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
        foreach (var element in root.DescendantsAndSelf())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
            if (element.HasElements) element.Nodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).Remove();
        }
        return root;
    }
    private static void Equivalent(string expected, string actual)
    {
        XElement e = Normalize(expected), a = Normalize(actual);
        Assert.True(XNode.DeepEquals(e, a), Difference(e, a, "ReportDocument"));
    }
    private static string Difference(XElement e, XElement a, string path)
    {
        if (e.Name != a.Name) return $"{path}:节点{e.Name} != {a.Name}";
        if (!e.HasElements && e.Value != a.Value) return $"{path}:值[{e.Value}] != [{a.Value}]";
        if (string.Join("|", e.Attributes()) != string.Join("|", a.Attributes())) return $"{path}:属性[{string.Join("|", e.Attributes())}] != [{string.Join("|", a.Attributes())}]";
        var ec = e.Elements().ToArray(); var ac = a.Elements().ToArray();
        if (ec.Length != ac.Length) return $"{path}:子项{string.Join(",",ec.Select(n=>n.Name))} != {string.Join(",",ac.Select(n=>n.Name))}";
        for (int index = 0; index < ec.Length; index++) if (!XNode.DeepEquals(ec[index], ac[index])) return Difference(ec[index], ac[index], path+"/"+ec[index].Name);
        return path+":XML不等";
    }
    private static void Populate(object value, int depth, HashSet<Type> ancestors)
    {
        Type type = value.GetType(); if (depth > 3 || !ancestors.Add(type)) return;
        foreach (PropertyInfo property in type.GetProperties().Where(p => p.CanWrite && p.SetMethod!.IsPublic && p.GetCustomAttribute<XmlIgnoreAttribute>() is null))
        {
            Type target = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object? item = null;
            if (target == typeof(string)) item = " \t中<&>文\r\nA\rB ";
            else if (target == typeof(bool)) item = true;
            // 有范围约束的条码比值必须用合法非整数样本；仍参加完整的新旧XML双向互读，不跳过该字段。
            else if (target == typeof(double)) item = property.Name == nameof(BarcodeObject.Code39WideBarRatio) ? 2.5 : 1.25;
            else if (target == typeof(int)) item = 2;
            else if (target.IsEnum) item = Enum.GetValues(target).GetValue(Enum.GetValues(target).Length-1);
            else if (target.IsArray || target.IsGenericType && target.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type element = target.IsArray ? target.GetElementType()! : target.GenericTypeArguments[0];
                object child = element == typeof(string) ? "引用<&>程序集, Version=1.2.3.4" : element == typeof(double) ? 2.5 : element == typeof(ReportComponent) ? new TextObject() : Activator.CreateInstance(element)!;
                if (!element.IsValueType && element != typeof(string)) Populate(child, depth+1, new(ancestors));
                if (target.IsArray) { Array array = Array.CreateInstance(element, 1); array.SetValue(child, 0); item = array; }
                else { var list = (IList)Activator.CreateInstance(target)!; list.Add(child); item = list; }
            }
            else if (!target.IsAbstract) { item = Activator.CreateInstance(target); if (item is not null) Populate(item, depth+1, new(ancestors)); }
            if (item is not null) property.SetValue(value, item);
        }
    }
}

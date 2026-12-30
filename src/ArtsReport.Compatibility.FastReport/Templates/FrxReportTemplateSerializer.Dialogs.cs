using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>识别有确定操作的声明式表单。未知事件、非单键级联和不支持的控件仍须由严格入口拒绝。</summary>
    /// <param name="page">报表根级的单个原生对话框。</param>
    /// <param name="report">仅接收成功解析的表单，不在导入期弹窗。</param>
    /// <param name="options">本次导入的兼容性诊断与拒绝策略。</param>
    private static void ReadDialog(XElement page, ReportDocument report, ReportLoadOptions options)
    {
        var nodes = page.Elements().ToArray();
        if (nodes.Length == 0 || nodes.Any(node => node.HasElements || node.Name.LocalName is not
            ("ButtonControl" or "LabelControl" or "TextBoxControl" or "DateTimePickerControl" or
                "CheckBoxControl" or "CheckedListBoxControl" or "ComboBoxControl")) ||
            page.DescendantsAndSelf().Any(node => node.Name.Namespace != XNamespace.None ||
                string.IsNullOrWhiteSpace((string?)node.Attribute("Name")) || node.Attributes().Any(a => a.Name.Namespace != XNamespace.None)))
        {
            ReportUnsupported(page, options, "FRX_ELEMENT_SKIPPED", "未识别的对话框结构，无法作为声明式参数页运行。");
            return;
        }

        // 先在当前导入树中投影联动。目标对话页稍后才会转换成模型，不能依赖已加入的 Dialogs。
        bool recognizedEvents = ProjectDialogEvent(page, report.ScriptCode);
        var dialog = ReadDialogElement(page);
        dialog.Controls = nodes.Select(ReadDialogElement).ToList();
        report.Dialogs.Add(dialog);
        if (FindDialogComboIssue(report, dialog, page) is { } issue)
        {
            ReportUnsupported(issue.Node, options, "FRX_DIALOG_INTERACTION_UNSUPPORTED", issue.Message);
            return;
        }
        if (!nodes.Any(c => (string?)c.Attribute("DialogResult") == "OK") ||
            nodes.Any(c => c.Name.LocalName is not ("ComboBoxControl" or "CheckBoxControl") && c.Attribute("DetailControl") is not null ||
                c.Name.LocalName == "CheckBoxControl" && (!IsSimpleDialogCheck(c) ||
                    c.Attribute("DetailControl") is not null && string.IsNullOrWhiteSpace((string?)c.Attribute("CheckedChangedEvent"))) ||
                c.Name.LocalName == "CheckedListBoxControl" && (string.IsNullOrWhiteSpace((string?)c.Attribute("DataColumn")) ||
                    (string?)c.Attribute("FilterOperation") is not (null or "Equal") ||
                    (string?)c.Attribute("Enabled") == "false" && c.Attribute("ArtsReport.EnableWhen") is null || (string?)c.Attribute("AutoFill") == "false") ||
                (string?)c.Attribute("FilterOperation") is not (null or "Equal" or "GreaterThanOrEqual" or "LessThanOrEqual")) ||
            !recognizedEvents ||
            report.Dialogs.SelectMany(item => item.Controls).Where(control => control.InputPath() is not null)
                .GroupBy(control => control.Name, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            ReportUnsupported(page, options, "FRX_DIALOG_INTERACTION_UNSUPPORTED", "保留对话框声明，暂不执行额外事件、自定义列表或多级联动。");
    }

    /// <summary>核对下拉列表的同页父子拓扑、绑定及候选来源。先解析所有连接，再判断子控件，允许明细先于主控件声明。</summary>
    /// <param name="report">已装入字典和关系的报表。</param>
    /// <param name="dialog">当前页的全部直接子控件。</param>
    /// <param name="page">保留原始行号的 XML 节点，用于定位首个不支持的控件。</param>
    /// <returns>不支持的声明和原因。普通绑定列表或两级单键联动返回空。</returns>
    private static (XElement Node, string Message)? FindDialogComboIssue(ReportDocument report, ReportDialogElement dialog, XElement page)
    {
        var combos = dialog.Controls.Where(control => control.Kind == "ComboBoxControl").ToArray();
        if (combos.Length == 0) return null;
        if (!string.IsNullOrWhiteSpace(report.ScriptCode) || page.Parent?.Elements("ScriptText").Any(node => !string.IsNullOrWhiteSpace(node.Value)) == true ||
            !string.IsNullOrWhiteSpace((string?)page.Parent?.Attribute("ScriptText")))
            return (page, "下拉列表只支持声明式数据绑定，不能依赖自定义脚本。");
        var controls = dialog.Controls.ToLookup(item => item.Name, StringComparer.OrdinalIgnoreCase);
        var details = new HashSet<ReportDialogElement>();
        var cachedLists = new HashSet<ReportDialogElement>();
        foreach (var master in combos)
        {
            if (controls[master.Name].Count() != 1) return (Node(master), "下拉列表名称不唯一，无法确定绑定对象。");
            if (master.Get("DetailControl") is not { } name) continue;
            var matches = controls[name];
            if (matches.Count() != 1 || matches.First() is not { Kind: "ComboBoxControl" } detail || detail.Name != name ||
                detail.Get("DetailControl") is not null || !details.Add(detail))
                return (Node(master), "明细必须是同页的唯一绑定下拉列表，不能共享明细、成环或继续级联。");
            var relation = ReportDialogCascade.FindRelation(report, master, detail);
            if (relation is null || !HasComboField(report.FindDataSource(relation.ParentDataSourceName), relation.ParentColumns.Trim()) ||
                !HasComboField(report.FindDataSource(relation.ChildDataSourceName), relation.ChildColumns.Trim()))
                return (Node(master), "两个下拉列表须通过唯一启用的同向单键关系连接，主表和明细表的键字段须可用。");
            // 只有明确由主表填充明细的原生列表对，才将静态条目视作缓存而非自定义数据。
            if (string.Equals(detail.Get("AutoFill"), "false", StringComparison.OrdinalIgnoreCase) &&
                master.Get("DropDownStyle") == "DropDownList" && detail.Get("DropDownStyle") == "DropDownList")
            {
                cachedLists.Add(master);
                cachedLists.Add(detail);
            }
        }
        foreach (var combo in combos)
        {
            string column = combo.Get("DataColumn") ?? string.Empty;
            var source = ReportFieldReference.FindSource(column, report.DataSources, static item => item.Name);
            if (source is null || !HasComboField(source, column[(source.Name.Length + 1)..]))
                return (Node(combo), "下拉列表须绑定启用数据源的有效字段，请检查 DataColumn。");
            // 原生级联中的 ItemsText 是保存时的候选缓存。只保留原值，运行期候选始终由当前数据行生成。
            if ((!cachedLists.Contains(combo) && !string.IsNullOrWhiteSpace(combo.Get("ItemsText"))) ||
                combo.Properties.Any(item => item.Name is "Items" or "SelectedItem" or "SelectedIndex" or "SelectedValue" or "ValueMember" or "DisplayMember" or "DataSource") ||
                combo.Get("DropDownStyle") is not (null or "DropDownList") || combo.Get("FilterOperation") is not (null or "Equal") ||
                !ReadComboFlag(combo, "Enabled", false) || !ReadComboFlag(combo, "AutoFill", details.Contains(combo)) ||
                !ReadComboFlag(combo, "AutoFilter", true))
                return (Node(combo), "只支持从数据字段自动生成选项的单选下拉列表。自定义项、手输、孤立明细和非等值筛选无法保真导入。");
        }
        return null;

        // 控件列表与页面直接子元素按原始顺序一一对应，重名控件也能定位。
        XElement Node(ReportDialogElement control) => page.Elements().ElementAt(dialog.Controls.IndexOf(control));
    }

    /// <summary>检查开关取值及是否允许关闭。无属性时使用原生默认值。</summary>
    /// <param name="combo">正在验证的下拉列表。</param>
    /// <param name="name">开关属性名。</param>
    /// <param name="allowFalse">当前主从角色能否关闭此属性。</param>
    /// <returns>属性省略或为支持的布尔值时返回真。</returns>
    private static bool ReadComboFlag(ReportDialogElement combo, string name, bool allowFalse) =>
        combo.Get(name) is not { } value || value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
        allowFalse && value.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>以内部字段名或完整路径核实显示列和连接键。无架构的内嵌 JSON 留给取数层推断，不主动读取外部来源。</summary>
    /// <param name="source">按字典内部名解析的字段来源。</param>
    /// <param name="path">移除表名前缀后的字段路径。</param>
    /// <returns>字段能唯一解析或属于可推断的内嵌 JSON 时返回真。</returns>
    private static bool HasComboField(ReportDataSource? source, string path)
    {
        if (source is not { Enabled: true } || string.IsNullOrWhiteSpace(path)) return false;
        if (source.Fields.Count == 0)
            return source.Kind == ReportDataSourceKind.Json && ReportDataSource.StartsWithJsonContainer(source.Source);
        return source.Fields.Count(field => field.Enabled && (string.Equals(field.Name, path, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(field.Path, path, StringComparison.OrdinalIgnoreCase))) == 1;
    }

    /// <summary>只允许读取二态勾选值。绑定业务列、三态或自动筛选均需要独立的运行时语义。</summary>
    /// <param name="node">勾选控件声明。</param>
    /// <returns>能否将其解释为普通的布尔输入。</returns>
    private static bool IsSimpleDialogCheck(XElement node) =>
        node.Name == "CheckBoxControl" && string.IsNullOrWhiteSpace((string?)node.Attribute("DataColumn")) &&
        (string?)node.Attribute("AutoFilter") is null or "false" or "False" &&
        (string?)node.Attribute("ThreeState") is null or "false" or "False" &&
        (string?)node.Attribute("CheckState") is null or "Checked" or "Unchecked" &&
        (node.Attribute("Checked") is null || bool.TryParse((string?)node.Attribute("Checked"), out _));

    /// <summary>只将单个完整的 C# 事件声明映射为控件启用条件或后续页面可见条件。脚本既不编译也不执行。</summary>
    /// <param name="page">当前表单。只接受本表单中的勾选来源，禁止反向依赖。</param>
    /// <param name="script">原始脚本文本。额外语句、其他方法、注释和字符串都不参与猜测。</param>
    /// <returns>无事件或事件完全符合可表示的声明时为真。失败时不新增任何声明。</returns>
    private static bool ProjectDialogEvent(XElement page, string script)
    {
        var events = page.DescendantsAndSelf().Attributes()
            .Where(a => a.Name.LocalName.EndsWith("Event", StringComparison.Ordinal) && a.Value.Length != 0).Take(2).ToArray();
        if (events.Length == 0) return true;
        if (events.Length == 1 && events[0].Annotation<ReportDocument>() is not null) return true;
        // 保存过的自动级联主控件可能只有默认事件名，而整份报表不存在事件代码。
        // 只接受该位置和默认命名，后续仍需通过字段、关系和同页单级拓扑检查。
        if (events.Length == 1 && string.IsNullOrWhiteSpace(script) && events[0].Name == "SelectedIndexChangedEvent" &&
            events[0].Parent is { } combo && combo.Name == "ComboBoxControl" && combo.Attribute("DetailControl") is not null &&
            events[0].Value == (string?)combo.Attribute("Name") + "_SelectedIndexChanged") return true;
        if (events.Length != 1 || script.Length is 0 or > 8192 || page.Parent is not { } root ||
            (string?)root.Attribute("ScriptLanguage") is not (null or "CSharp") ||
            root.Elements("ScriptText").Count() + (root.Attribute("ScriptText") is null ? 0 : 1) != 1) return false;
        const string pattern = """
            \A \s* (?: using \s+ [\w.]+ \s* ; \s* )*
            namespace \s+ FastReport \s* \{ \s* public \s+ class \s+ ReportScript \s* \{ \s*
            private \s+ void \s+ (?<method>[a-zA-Z_]\w*) \s* \( \s* object \s+ sender \s* , \s*
            (?<args>EventArgs|FormClosedEventArgs) \s+ e \s* \) \s* \{ \s*
            (?<target>[a-zA-Z_]\w*) \s* \. \s* (?<member>Enabled|Visible) \s* = \s*
            (?<check>[a-zA-Z_]\w*) \s* \. \s* Checked \s* ; \s* \} \s* \} \s* \} \s* \z
            """;
        var match = Regex.Match(script, pattern, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking);
        var handler = events[0];
        if (!match.Success || match.Groups["method"].Value != handler.Value) return false;
        string name = match.Groups["check"].Value;
        string targetName = match.Groups["target"].Value;
        var members = root.Elements("DialogPage").SelectMany(item => item.Elements().Prepend(item)).ToArray();
        var checks = members.Where(item => (string?)item.Attribute("Name") == name).ToArray();
        var targets = members.Where(item => (string?)item.Attribute("Name") == targetName).ToArray();
        if (checks.Length != 1 || targets.Length != 1 || checks[0].Parent != page || !IsSimpleDialogCheck(checks[0])) return false;
        var target = targets[0];
        string property;
        if (handler.Name == "CheckedChangedEvent" && handler.Parent == checks[0] && match.Groups["args"].Value == "EventArgs" &&
            match.Groups["member"].Value == "Enabled" && target.Parent == page && target.Name.LocalName is "TextBoxControl" or "CheckedListBoxControl" &&
            (checks[0].Attribute("DetailControl") is null || (string?)checks[0].Attribute("DetailControl") == targetName))
            property = "ArtsReport.EnableWhen";
        else if (handler.Name == "FormClosedEvent" && handler.Parent == page && match.Groups["args"].Value == "FormClosedEventArgs" &&
            match.Groups["member"].Value == "Visible" && page.ElementsAfterSelf("DialogPage").Contains(target))
            property = "ArtsReport.VisibleWhen";
        else return false;
        string path = name + ".Checked";
        if (target.Attribute(property) is { } existing) return existing.Value == path;
        target.SetAttributeValue(property, path);
        return true;
    }

    /// <summary>保留声明属性，不将控件的 Name 写入普通属性集合。</summary>
    /// <param name="node">已校验的控件或表单节点。</param>
    /// <returns>无运行时输入和行为的声明对象。</returns>
    private static ReportDialogElement ReadDialogElement(XElement node) => new()
    {
        Kind = node.Name.LocalName,
        Name = node.Attribute("Name")!.Value,
        Properties = node.Attributes().Where(a => a.Name != "Name")
            .Select(a => new ReportDialogProperty { Name = a.Name.LocalName, Value = a.Value }).ToList(),
    };

    /// <summary>仅允许写出已识别的对话框控件，避免由其他模板格式构造任意 FRX 根节点。</summary>
    /// <param name="item">待保存的声明对象。</param>
    /// <param name="page">是否为报表根层的表单。</param>
    /// <returns>带设计默认值的 FRX 节点。</returns>
    private static XElement WriteDialog(ReportDialogElement item, bool page)
    {
        if (page ? item.Kind != "DialogPage" : item.Controls.Count > 0 || item.Kind is not
            ("ButtonControl" or "LabelControl" or "TextBoxControl" or "DateTimePickerControl" or
            "CheckBoxControl" or "CheckedListBoxControl" or "ComboBoxControl"))
            throw new ReportTemplateSerializationException("对话框包含不支持的控件层级或类型。");
        XElement element = new(item.Kind, new XAttribute("Name", item.Name));
        foreach (var property in item.Properties)
        {
            if (!IsValidXmlElementName(property.Name) || property.Name is "xmlns" or "Name")
                throw new ReportTemplateSerializationException("对话框控件属性名无效。");
            element.Add(new XAttribute(property.Name, property.Value));
        }
        foreach (var control in item.Controls) element.Add(WriteDialog(control, false));
        return element;
    }
}

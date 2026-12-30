using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State.Wizard;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>列出当前数据字典和内嵌 JSON 的简单字段。与报表向导共享字段识别，不连接外部数据源。</summary>
    /// <returns>可作为运行筛选条件的表名和字段名。</returns>
    internal IEnumerable<string> DialogColumns()
    {
        var draft = new ReportWizardModel(Report);
        foreach (var source in draft.Sources)
        {
            draft.Choose(source);
            foreach (string field in draft.Available) yield return source.Name + "." + field;
        }
    }

    /// <summary>创建含确定和取消操作的独立参数页，自动分配全报表唯一的控件名。</summary>
    /// <returns>可继续添加输入、筛选和说明的表单。</returns>
    internal ReportDialogElement AddDialog()
    {
        var page = NewDialogElement("DialogPage", "Form", "报表参数");
        var ok = NewDialogElement("ButtonControl", "Ok", "确定");
        var cancel = NewDialogElement("ButtonControl", "Cancel", "取消");
        SetDialogProperty(ok, "DialogResult", "OK");
        SetDialogProperty(cancel, "DialogResult", "Cancel");
        page.Controls.AddRange([ok, cancel]);
        ArrangeDialog(page);
        UpdateReportMetadata(report => report.Dialogs.Add(page));
        return page;
    }

    /// <summary>添加声明式控件，日期按固定格式保存，多选列表只保存字段路径。</summary>
    /// <param name="page">当前模板中的参数页。</param>
    /// <param name="kind">支持的原生控件类型。</param>
    /// <returns>新增元素，失效页面或缺少多选数据列时返回空。</returns>
    internal ReportDialogElement? AddDialogControl(ReportDialogElement page, string kind)
    {
        if (!Report.Dialogs.Contains(page)) return null;
        var control = kind switch
        {
            "LabelControl" => NewDialogElement(kind, "Label", "请输入查询条件"),
            "TextBoxControl" => NewDialogElement(kind, "TextBox", ""),
            "DateTimePickerControl" => NewDialogElement(kind, "Date", ""),
            "CheckBoxControl" => NewDialogElement(kind, "CheckBox", "启用筛选"),
            "ComboBoxControl" => NewDialogElement(kind, "ComboBox", ""),
            "CheckedListBoxControl" => NewDialogElement(kind, "List", ""),
            _ => null,
        };
        if (control is null) return null;
        if (kind == "DateTimePickerControl")
            SetDialogProperty(control, "Value", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (kind is "CheckedListBoxControl" or "ComboBoxControl")
        {
            if (DialogColumns().FirstOrDefault() is not { } field) return null;
            SetDialogProperty(control, "DataColumn", field);
            if (kind == "ComboBoxControl") SetDialogProperty(control, "DropDownStyle", "DropDownList");
            else SetDialogProperty(control, "CheckOnClick", "true");
        }
        UpdateReportMetadata(_ =>
        {
            page.Controls.Insert(page.Controls.Count(item => item.Kind != "ButtonControl"), control);
            ArrangeDialog(page);
        });
        return control;
    }

    /// <summary>编辑表单标题、说明、默认值或筛选字段。禁止将属性编辑器用作事件脚本写入口。</summary>
    /// <param name="item">当前文档内的表单或单个控件。</param>
    /// <param name="key">受支持的控件属性。</param>
    /// <param name="value">设计值，清空筛选字段表示取消筛选。</param>
    internal void EditDialogProperty(ReportDialogElement item, string key, string value)
    {
        if (!Report.Dialogs.Any(page => page == item || page.Controls.Contains(item)) || item.Get(key) == value) return;
        bool allowed = key switch
        {
            "Text" => item.Kind is "DialogPage" or "LabelControl" or "TextBoxControl" or "ButtonControl" or "CheckBoxControl",
            "Checked" => item.Kind == "CheckBoxControl" && bool.TryParse(value, out _),
            "ArtsReport.VisibleWhen" => item.Kind == "DialogPage" && (value == "" || Report.Dialogs.TakeWhile(p => p != item)
                .SelectMany(p => p.Controls).Any(control => control.Kind == "CheckBoxControl" && control.InputPath() == value)),
            "ArtsReport.EnableWhen" => item.Kind is "TextBoxControl" or "CheckedListBoxControl" or "DateTimePickerControl" &&
                (value == "" || Report.Dialogs.Single(p => p.Controls.Contains(item)).Controls.Any(control =>
                    control.Kind == "CheckBoxControl" && control.InputPath() == value)),
            "Value" => item.Kind == "DateTimePickerControl" && DateTime.TryParseExact(value, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "DataColumn" => item.InputPath() is not null && (value.Contains('.') ||
                value == "" && item.Kind is not ("CheckedListBoxControl" or "ComboBoxControl")),
            "DetailControl" => item.Kind == "ComboBoxControl" && (value == "" || DialogDetails(item).Any(control => control.Name == value)),
            "AutoFilter" => item.Kind == "ComboBoxControl" && bool.TryParse(value, out _),
            "FilterOperation" => item.Kind is "TextBoxControl" or "DateTimePickerControl" &&
                value is "Equal" or "GreaterThanOrEqual" or "LessThanOrEqual",
            _ => false,
        };
        if (!allowed) return;
        UpdateReportMetadata(_ =>
        {
            if (key == "DetailControl") UnlinkDialogCombo(item);
            if (key != "DetailControl" || value != "") SetDialogProperty(item, key, value);
            if (item.Kind == "ComboBoxControl" && key is "DataColumn" or "DetailControl")
            {
                item.Properties.RemoveAll(p => p.Name == "ItemsText");
                ClearOrphanedDialogLinks();
            }
        });
    }

    /// <summary>只允许同页单层联动，各从框仅由一个主框驱动，不根据控件的上下位置判断关系。</summary>
    /// <param name="master">已绑定显示字段的下拉框。</param>
    /// <returns>具有唯一启用关系且尚未被其他下拉框占用的候选。</returns>
    internal IEnumerable<ReportDialogElement> DialogDetails(ReportDialogElement master)
    {
        var page = Report.Dialogs.Find(item => item.Controls.Contains(master));
        if (page is null || page.Controls.Any(c => c.Kind == "ComboBoxControl" && c.Get("DetailControl") == master.Name))
            yield break;
        foreach (var item in page.Controls)
        {
            if (item.Get("DetailControl") is { Length: > 0 } ||
                page.Controls.Any(c => c != master && c.Kind == "ComboBoxControl" && c.Get("DetailControl") == item.Name)) continue;
            if (ReportDialogCascade.FindRelation(Report, master, item) is not null) yield return item;
        }
    }

    /// <summary>解绑后原生缓存的子列表和没有对应脚本的选择事件不再适用，恢复为直接读取绑定列。</summary>
    private void UnlinkDialogCombo(ReportDialogElement master)
    {
        if (master.Kind != "ComboBoxControl" || master.Get("DetailControl") is not { Length: > 0 } name) return;
        var page = Report.Dialogs.Find(p => p.Controls.Contains(master));
        page?.Controls.Find(c => c.Name == name && c.Kind == "ComboBoxControl")
            ?.Properties.RemoveAll(p => p.Name is "AutoFill" or "ItemsText");
        master.Properties.RemoveAll(p => p.Name is "DetailControl" or "ItemsText" ||
            p.Name == "SelectedIndexChangedEvent" && string.IsNullOrWhiteSpace(Report.ScriptCode));
    }

    /// <summary>移动或移除参数页及其中的输入。确定和取消操作固定保留在表单底部。</summary>
    /// <param name="item">当前页面或其中的控件。</param>
    /// <param name="offset">负一上移、正一下移，空值移除。</param>
    internal void ChangeDialogOrder(ReportDialogElement item, int? offset)
    {
        if (item.Kind == "ButtonControl" || offset is not (null or 1 or -1)) return;
        var parent = Report.Dialogs.Find(page => page.Controls.Contains(item));
        var items = parent?.Controls ?? Report.Dialogs;
        int index = items.IndexOf(item);
        if (index < 0) return;
        int target = index + offset.GetValueOrDefault();
        if (target < 0 || target >= items.Count || items[target].Kind == "ButtonControl") return;
        UpdateReportMetadata(_ =>
        {
            if (offset is null) UnlinkDialogCombo(item);
            items.RemoveAt(index);
            if (offset.HasValue) items.Insert(target, item);
            if (parent is not null) ArrangeDialog(parent);
            ClearOrphanedDialogLinks();
        });
    }

    /// <summary>删除复选框或调整表单先后关系时同步移除无效关联，撤销时随页面顺序一起恢复。</summary>
    private void ClearOrphanedDialogLinks()
    {
        var prior = new HashSet<string?>(StringComparer.Ordinal);
        foreach (var page in Report.Dialogs)
        {
            page.Properties.RemoveAll(p => p.Name == "ArtsReport.VisibleWhen" && !prior.Contains(p.Value));
            var current = page.Controls.Where(item => item.Kind == "CheckBoxControl").Select(item => item.InputPath()).ToHashSet();
            foreach (var item in page.Controls)
            {
                item.Properties.RemoveAll(p => p.Name == "ArtsReport.EnableWhen" && !current.Contains(p.Value));
                if (item.Kind != "ComboBoxControl" || ImportDiagnostics.Any(d => d.Code == "FRX_DIALOG_INTERACTION_UNSUPPORTED"))
                    continue;
                if (item.Get("DetailControl") is { Length: > 0 } name && !DialogDetails(item).Any(c => c.Name == name))
                    UnlinkDialogCombo(item);
            }
            prior.UnionWith(current);
        }
    }

    /// <summary>生成不会与现有表单或控件重名的可引用元素。</summary>
    /// <param name="kind">控件类型。</param>
    /// <param name="prefix">自动命名前缀。</param>
    /// <param name="text">初始文字。</param>
    /// <returns>尚未加入文档的元素。</returns>
    private ReportDialogElement NewDialogElement(string kind, string prefix, string text)
    {
        var names = Report.Dialogs.SelectMany(page => page.Controls.Prepend(page)).Select(item => item.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        int index = 1;
        while (names.Contains(prefix + index)) index++;
        var item = new ReportDialogElement { Kind = kind, Name = prefix + index };
        SetDialogProperty(item, "Text", text);
        return item;
    }

    /// <summary>同步设计顺序与原生表单位置，使用独立的双按钮行。</summary>
    /// <param name="page">需要重新排列的参数页。</param>
    private static void ArrangeDialog(ReportDialogElement page)
    {
        int top = 16;
        foreach (var input in page.Controls.OrderBy(item => item.Kind == "ButtonControl"))
        {
            bool button = input.Kind == "ButtonControl";
            int height = input.Kind == "CheckedListBoxControl" ? 144 : 26;
            SetDialogProperty(input, "Left", button ? input.Get("DialogResult") == "OK" ? "200" : "300" : "16");
            SetDialogProperty(input, "Top", top.ToString(CultureInfo.InvariantCulture));
            SetDialogProperty(input, "Width", button ? "84" : "368");
            SetDialogProperty(input, "Height", height.ToString(CultureInfo.InvariantCulture));
            if (!button) top += height + 10;
        }
        SetDialogProperty(page, "Width", "400");
        SetDialogProperty(page, "Height", (top + 72).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>按属性名原位更新，保留原生属性顺序和未识别内容。</summary>
    /// <param name="item">需要修改的表单或控件。</param>
    /// <param name="key">原生属性名。</param>
    /// <param name="value">新的声明值。</param>
    private static void SetDialogProperty(ReportDialogElement item, string key, string value)
    {
        var current = item.Properties.Find(property => property.Name == key);
        if (key == "Checked" && item.Get("CheckState") is not null)
            SetDialogProperty(item, "CheckState", bool.TryParse(value, out bool flag) && flag ? "Checked" : "Unchecked");
        if (current is null) item.Properties.Add(new ReportDialogProperty { Name = key, Value = value });
        else current.Value = value;
    }
}

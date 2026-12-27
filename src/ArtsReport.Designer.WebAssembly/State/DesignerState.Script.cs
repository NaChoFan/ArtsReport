using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Scripting.LanguageService;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>提供设计器脚本视图切换、事件方法定位、自动生成骨架与静态分析状态管理。</summary>
public sealed partial class DesignerState
{
    private ReportScriptAnalysis? _cachedScriptAnalysis;
    private string? _cachedScriptSource;
    private int _cachedScriptVersion;
    private int _scriptDocumentRevision;

    /// <summary>获取当前主工作区是否处于 C# 脚本代码视图。</summary>
    public bool IsScriptEditorOpen { get; private set; }

    /// <summary>获取最近请求定位的高亮方法名；未指定方法时为空。</summary>
    public string? FocusedScriptMethod { get; private set; }

    /// <summary>获取最近请求在代码编辑器中选中的起始字符偏移。</summary>
    public int? ScriptSelectionStart { get; private set; }

    /// <summary>获取最近请求在代码编辑器中选中的字符长度。</summary>
    public int? ScriptSelectionLength { get; private set; }

    /// <summary>获取最近请求定位的目标行号（1 基）。</summary>
    public int? ScriptFocusLine { get; private set; }

    /// <summary>获取脚本定位请求版本号，每次定位自增以驱动前端滚动与选区更新。</summary>
    public int ScriptFocusVersion { get; private set; }

    /// <summary>获取或设置当前脚本编辑器使用的语言服务实现；默认使用纯本地离线 Roslyn 语言服务。</summary>
    public IReportScriptLanguageService ScriptLanguageService { get; set; } = LocalReportScriptLanguageService.Instance;

    /// <summary>请求当前报表脚本在指定光标处的智能补全候选项，过程零执行。</summary>
    /// <param name="scriptCode">编辑器当前文本。</param>
    /// <param name="cursorOffset">光标字符偏移。</param>
    /// <param name="explicitTrigger">是否为快捷键显式触发。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>补全结果。</returns>
    public Task<ReportScriptCompletionResult> GetScriptCompletionsAsync(
        string scriptCode,
        int cursorOffset,
        bool explicitTrigger,
        CancellationToken cancellationToken = default) =>
        ScriptLanguageService.GetCompletionsAsync(Report, scriptCode, cursorOffset, explicitTrigger, cancellationToken);

    /// <summary>请求当前报表脚本在指定位置的符号悬浮说明，过程零执行。</summary>
    /// <param name="scriptCode">编辑器当前文本。</param>
    /// <param name="cursorOffset">悬停字符偏移。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>命中的符号说明；未命中时返回空。</returns>
    public Task<ReportScriptHoverInfo?> GetScriptHoverAsync(
        string scriptCode,
        int cursorOffset,
        CancellationToken cancellationToken = default) =>
        ScriptLanguageService.GetHoverAsync(Report, scriptCode, cursorOffset, cancellationToken);

    /// <summary>获取当前报表的只读脚本静态分析结果（含方法清单、C# 语法错误、事件绑定和显示规则状态）。</summary>
    public ReportScriptAnalysis GetScriptAnalysis()
    {
        string current = Report.ScriptCode ?? string.Empty;
        if (_cachedScriptAnalysis is not null && _cachedScriptVersion == _scriptDocumentRevision
            && string.Equals(_cachedScriptSource, current, StringComparison.Ordinal))
            return _cachedScriptAnalysis;
        _cachedScriptAnalysis = ReportScriptInspector.Analyze(Report);
        _cachedScriptSource = current;
        _cachedScriptVersion = _scriptDocumentRevision;
        return _cachedScriptAnalysis;
    }

    /// <summary>打开主工作区的脚本代码视图，并可选定位到指定方法或行号。</summary>
    /// <param name="focusMethodName">可选的目标方法名。</param>
    public void OpenScriptEditor(string? focusMethodName = null)
    {
        IsScriptEditorOpen = true;
        if (!string.IsNullOrWhiteSpace(focusMethodName))
        {
            string trimmed = focusMethodName.Trim();
            FocusedScriptMethod = trimmed;
            if (ReportScriptInspector.FindMethod(Report.ScriptCode, trimmed) is { } method)
                SetScriptFocusRange(method.StartOffset, method.EndOffset - method.StartOffset, method.StartLine);
            else
                SetScriptFocusRange(0, 0, 1);
        }
        NotifyChanged();
    }

    /// <summary>关闭脚本代码视图并回到当前设计画布。</summary>
    public void CloseScriptEditor()
    {
        if (!IsScriptEditorOpen) return;
        IsScriptEditorOpen = false;
        NotifyChanged();
    }

    /// <summary>请求脚本编辑器定位并高亮指定字符区间。</summary>
    /// <param name="startOffset">起始字符偏移。</param>
    /// <param name="length">选中长度。</param>
    /// <param name="line">目标行号（1 基）。</param>
    /// <param name="methodName">可选的关联方法名。</param>
    public void FocusScriptRange(int startOffset, int length, int line, string? methodName = null)
    {
        IsScriptEditorOpen = true;
        FocusedScriptMethod = methodName;
        SetScriptFocusRange(startOffset, length, line);
        NotifyChanged();
    }

    /// <summary>更新报表级开始或结束事件处理器名称。</summary>
    /// <param name="isFinishEvent">为真时更新 FinishReportEvent，否则更新 StartReportEvent。</param>
    /// <param name="handlerName">事件处理器名称，空白时清空绑定。</param>
    public void UpdateReportLifecycleEvent(bool isFinishEvent, string? handlerName)
    {
        string normalized = handlerName?.Trim() ?? string.Empty;
        string current = isFinishEvent ? Report.FinishReportEvent : Report.StartReportEvent;
        if (string.Equals(current, normalized, StringComparison.Ordinal)) return;
        CaptureEditSnapshot();
        if (isFinishEvent) Report.FinishReportEvent = normalized;
        else Report.StartReportEvent = normalized;
        MarkChanged();
    }

    /// <summary>为组件查看或自动生成事件处理器方法并跳转到脚本编辑器定位。</summary>
    /// <param name="component">目标组件（支持普通组件、容器子项与表格单元格内嵌对象）。</param>
    /// <param name="eventName">事件名，如 BeforePrint、AfterData。</param>
    /// <param name="snippetKind">首次生成方法时选用的代码骨架类型。</param>
    public void EnsureAndOpenComponentEvent(
        ReportComponent component,
        string eventName,
        ReportScriptSnippetKind? snippetKind = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (string.IsNullOrWhiteSpace(eventName)) return;
        string normalizedEvent = eventName.Trim();
        string existingHandler = GetComponentScriptEventCode(component, normalizedEvent).Trim();
        string handlerName = string.IsNullOrWhiteSpace(existingHandler)
            ? ReportScriptInspector.BuildDefaultHandlerName(component.Name, normalizedEvent)
            : existingHandler;

        ReportScriptSnippetKind resolvedKind = snippetKind ?? (component is CheckBoxObject
            ? ReportScriptSnippetKind.SingleCheckBox
            : ReportScriptSnippetKind.EmptyEventHandler);
        string? fieldPath = ResolveSuggestedFieldPath(component);
        string? secondBox = component is CheckBoxObject ? FindSiblingCheckBoxName(component) : null;
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(
            Report.ScriptCode,
            handlerName,
            resolvedKind,
            fieldPath,
            component.Name,
            secondBox);

        bool bindingChanged = !string.Equals(existingHandler, edit.HandlerName, StringComparison.Ordinal);
        if (bindingChanged || edit.Inserted)
        {
            CaptureEditSnapshot();
            if (bindingChanged) SetComponentScriptEventCore(component, normalizedEvent, edit.HandlerName);
            if (edit.Inserted) Report.ScriptCode = edit.ScriptCode;
            StatusMessage = edit.Inserted
                ? $"已生成事件方法 {edit.HandlerName} 并绑定到 {component.Name}.{normalizedEvent}。"
                : $"已将 {component.Name}.{normalizedEvent} 绑定到 {edit.HandlerName}。";
            MarkChanged();
        }

        IsScriptEditorOpen = true;
        FocusedScriptMethod = edit.HandlerName;
        SetScriptFocusRange(edit.SelectionStart, edit.SelectionLength, edit.StartLine);
        NotifyChanged();
    }

    /// <summary>为报表带查看或自动生成 BeforePrint 事件方法并跳转到脚本编辑器。</summary>
    /// <param name="band">目标报表带。</param>
    public void EnsureAndOpenBandEvent(ReportBand band)
    {
        ArgumentNullException.ThrowIfNull(band);
        string existing = band.BeforePrintEvent?.Trim() ?? string.Empty;
        string handlerName = string.IsNullOrWhiteSpace(existing)
            ? ReportScriptInspector.BuildDefaultHandlerName(band.Name, "BeforePrint")
            : existing;
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(Report.ScriptCode, handlerName);
        bool bindingChanged = !string.Equals(existing, edit.HandlerName, StringComparison.Ordinal);
        if (bindingChanged || edit.Inserted)
        {
            CaptureEditSnapshot();
            if (bindingChanged) band.BeforePrintEvent = edit.HandlerName;
            if (edit.Inserted) Report.ScriptCode = edit.ScriptCode;
            StatusMessage = edit.Inserted
                ? $"已生成报表带事件方法 {edit.HandlerName}。"
                : $"已将 {band.Name}.BeforePrint 绑定到 {edit.HandlerName}。";
            MarkChanged();
        }
        IsScriptEditorOpen = true;
        FocusedScriptMethod = edit.HandlerName;
        SetScriptFocusRange(edit.SelectionStart, edit.SelectionLength, edit.StartLine);
        NotifyChanged();
    }

    /// <summary>为报表级开始/结束事件查看或自动生成处理器并跳转到脚本编辑器。</summary>
    /// <param name="isFinishEvent">为真时处理 FinishReportEvent，否则处理 StartReportEvent。</param>
    public void EnsureAndOpenReportEvent(bool isFinishEvent)
    {
        string eventName = isFinishEvent ? "FinishReport" : "StartReport";
        string existing = (isFinishEvent ? Report.FinishReportEvent : Report.StartReportEvent)?.Trim() ?? string.Empty;
        string handlerName = string.IsNullOrWhiteSpace(existing)
            ? ReportScriptInspector.BuildDefaultHandlerName(Report.Name, eventName)
            : existing;
        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(Report.ScriptCode, handlerName);
        bool bindingChanged = !string.Equals(existing, edit.HandlerName, StringComparison.Ordinal);
        if (bindingChanged || edit.Inserted)
        {
            CaptureEditSnapshot();
            if (bindingChanged)
            {
                if (isFinishEvent) Report.FinishReportEvent = edit.HandlerName;
                else Report.StartReportEvent = edit.HandlerName;
            }
            if (edit.Inserted) Report.ScriptCode = edit.ScriptCode;
            MarkChanged();
        }
        IsScriptEditorOpen = true;
        FocusedScriptMethod = edit.HandlerName;
        SetScriptFocusRange(edit.SelectionStart, edit.SelectionLength, edit.StartLine);
        NotifyChanged();
    }

    /// <summary>向报表脚本中插入一个符合只读显示规则的常用方法模板，支持单步撤销。</summary>
    /// <param name="snippetKind">模板类型。</param>
    /// <param name="fieldPath">目标字段路径，如“基本信息.民族”。</param>
    /// <param name="matchValue">示例比较值。</param>
    public void InsertScriptTemplate(ReportScriptSnippetKind snippetKind, string? fieldPath = null, string? matchValue = null)
    {
        ReportComponent? activeTarget = SelectedCellObject ?? SelectedComponent;
        string? primary = activeTarget is CheckBoxObject check ? check.Name : GetAvailableCheckBoxes().FirstOrDefault().Component?.Name;
        string? secondary = activeTarget is CheckBoxObject ? FindSiblingCheckBoxName(activeTarget)
            : GetAvailableCheckBoxes().Skip(1).FirstOrDefault().Component?.Name;
        string handlerName = BuildSuggestedScriptHandlerName(snippetKind, primary ?? activeTarget?.Name);
        InsertScriptTemplate(snippetKind, handlerName, fieldPath, primary, secondary, matchValue, bindPrimaryBeforePrint: activeTarget is CheckBoxObject);
    }

    /// <summary>按用户配置向报表脚本插入代码模板，可选同步绑定目标复选框的 BeforePrint 事件，整体支持单步撤销。</summary>
    /// <param name="snippetKind">模板类型。</param>
    /// <param name="handlerName">期望生成的事件方法名；为空时自动生成唯一名称。</param>
    /// <param name="fieldPath">字段路径，如“数据源.字段名”。</param>
    /// <param name="primaryComponentName">主复选框名称。</param>
    /// <param name="secondaryComponentName">次复选框名称（互斥两项或多选分支时使用）。</param>
    /// <param name="matchValue">匹配常量值。</param>
    /// <param name="bindPrimaryBeforePrint">是否将所选主复选框（及互斥场景下未绑定的次复选框）的 BeforePrint 绑定到新方法。</param>
    public void InsertScriptTemplate(
        ReportScriptSnippetKind snippetKind,
        string? handlerName,
        string? fieldPath,
        string? primaryComponentName,
        string? secondaryComponentName,
        string? matchValue,
        bool bindPrimaryBeforePrint)
    {
        ReportComponent? activeTarget = SelectedCellObject ?? SelectedComponent;
        string resolvedPrimary = string.IsNullOrWhiteSpace(primaryComponentName)
            ? (activeTarget is CheckBoxObject box ? box.Name : "CheckBox1")
            : primaryComponentName.Trim();
        string? resolvedSecondary = string.IsNullOrWhiteSpace(secondaryComponentName)
            ? null
            : secondaryComponentName.Trim();
        string resolvedHandler = string.IsNullOrWhiteSpace(handlerName)
            ? BuildSuggestedScriptHandlerName(snippetKind, resolvedPrimary)
            : MakeUniqueScriptMethodName(handlerName.Trim());
        string? resolvedField = string.IsNullOrWhiteSpace(fieldPath) ? ResolveSuggestedFieldPath(activeTarget) : fieldPath.Trim();

        ReportScriptEditResult edit = ReportScriptInspector.EnsureEventHandler(
            Report.ScriptCode,
            resolvedHandler,
            snippetKind,
            resolvedField,
            resolvedPrimary,
            resolvedSecondary,
            matchValue);

        CaptureEditSnapshot();
        Report.ScriptCode = edit.ScriptCode;
        if (bindPrimaryBeforePrint && snippetKind != ReportScriptSnippetKind.EmptyEventHandler)
        {
            BindCheckBoxBeforePrintIfUnbound(resolvedPrimary, edit.HandlerName, overwriteExisting: true);
            if (snippetKind is ReportScriptSnippetKind.MutualCheckBoxPair or ReportScriptSnippetKind.SwitchCheckBoxGroup
                && !string.IsNullOrWhiteSpace(resolvedSecondary))
            {
                BindCheckBoxBeforePrintIfUnbound(resolvedSecondary, edit.HandlerName, overwriteExisting: false);
            }
        }

        StatusMessage = $"已插入脚本方法 {edit.HandlerName}。";
        MarkChanged();
        FocusScriptRange(edit.SelectionStart, edit.SelectionLength, edit.StartLine, edit.HandlerName);
    }

    /// <summary>根据模板类型与目标组件名生成不与现有脚本重名的建议事件方法名。</summary>
    /// <param name="snippetKind">模板类型。</param>
    /// <param name="ownerName">目标组件或对象名称。</param>
    /// <returns>唯一合法的 C# 事件方法名。</returns>
    public string BuildSuggestedScriptHandlerName(ReportScriptSnippetKind snippetKind, string? ownerName = null)
    {
        string baseName = string.IsNullOrWhiteSpace(ownerName) ? "CheckBox1" : ownerName.Trim();
        string preferred = snippetKind switch
        {
            ReportScriptSnippetKind.SingleCheckBox => $"{baseName}_BeforePrint",
            ReportScriptSnippetKind.MutualCheckBoxPair => $"{baseName}_Mutual_BeforePrint",
            ReportScriptSnippetKind.SwitchCheckBoxGroup => $"{baseName}_Switch_BeforePrint",
            _ => $"{(string.IsNullOrWhiteSpace(ownerName) ? "Report" : baseName)}_BeforePrint",
        };
        return MakeUniqueScriptMethodName(preferred);
    }

    /// <summary>枚举当前模板中的所有复选框组件（含容器与表格单元格内嵌对象）及其所在报表带名称。</summary>
    public IReadOnlyList<(CheckBoxObject Component, string BandName)> GetAvailableCheckBoxes()
    {
        List<(CheckBoxObject Component, string BandName)> result = [];
        HashSet<ReportComponent> visited = [];
        foreach (ReportBand band in Report.Pages.SelectMany(page => page.Bands))
        {
            Stack<ReportComponent> stack = new(band.Components.AsEnumerable().Reverse());
            while (stack.TryPop(out ReportComponent? component))
            {
                if (!visited.Add(component)) continue;
                if (component is CheckBoxObject box && !string.IsNullOrWhiteSpace(box.Name))
                    result.Add((box, band.Name));
                if (component is ContainerObject container)
                {
                    for (int index = container.Components.Count - 1; index >= 0; index--)
                        stack.Push(container.Components[index]);
                }
                else if (component is TableObject table)
                {
                    foreach (ReportComponent cellChild in table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Components).Reverse())
                        stack.Push(cellChild);
                }
            }
        }
        return result;
    }

    private void BindCheckBoxBeforePrintIfUnbound(string checkBoxName, string handlerName, bool overwriteExisting)
    {
        CheckBoxObject? target = GetAvailableCheckBoxes()
            .FirstOrDefault(item => string.Equals(item.Component.Name, checkBoxName, StringComparison.Ordinal))
            .Component;
        if (target is null) return;
        string existing = GetComponentScriptEventCode(target, "BeforePrint").Trim();
        if (!overwriteExisting && !string.IsNullOrWhiteSpace(existing)) return;
        SetComponentScriptEventCore(target, "BeforePrint", handlerName);
    }

    /// <summary>在事件列表中选中对应的报表、报表带或组件，并可选切回画布查看。</summary>
    /// <param name="usage">事件绑定记录。</param>
    /// <param name="switchToCanvas">为真时关闭脚本视图并定位到画布对象。</param>
    public void SelectScriptEventOwner(ReportScriptEventUsage usage, bool switchToCanvas = false)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (switchToCanvas) IsScriptEditorOpen = false;
        if (usage.OwnerKind == "Report")
        {
            SelectReport();
            return;
        }
        if (usage.OwnerKind == "Band")
        {
            ReportBand? band = Report.Pages.SelectMany(p => p.Bands).FirstOrDefault(b => b.Id == usage.OwnerId);
            if (band is not null) SelectBand(band);
            return;
        }
        foreach (ReportPage page in Report.Pages)
        {
            foreach (ReportBand band in page.Bands)
            {
                if (TrySelectComponentById(band, usage.OwnerId)) return;
            }
        }
    }

    /// <summary>获取当前报表所有已启用的“数据源.字段”路径列表，供脚本模板快速选取。</summary>
    public IReadOnlyList<string> GetAvailableQualifiedFields()
    {
        List<string> fields = [];
        foreach (ReportDataSource source in Report.DataSources.Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.Name)))
        {
            foreach (ReportDataField field in source.Fields.Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.Name)))
                fields.Add($"{source.Name}.{field.Name}");
        }
        return fields;
    }

    private void InvalidateScriptAnalysis()
    {
        unchecked { _scriptDocumentRevision++; }
    }

    private void SetScriptFocusRange(int startOffset, int length, int line)
    {
        ScriptSelectionStart = Math.Max(0, startOffset);
        ScriptSelectionLength = Math.Max(0, length);
        ScriptFocusLine = Math.Max(1, line);
        unchecked { ScriptFocusVersion++; }
    }

    private static void SetComponentScriptEventCore(ReportComponent component, string eventName, string handlerName)
    {
        ReportScriptEventBinding? binding = component.ScriptEvents.FirstOrDefault(item =>
            string.Equals(item.EventName, eventName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(handlerName))
        {
            if (binding is not null) component.ScriptEvents.Remove(binding);
            return;
        }
        if (binding is null)
            component.ScriptEvents.Add(new ReportScriptEventBinding { EventName = eventName, Code = handlerName });
        else
            binding.Code = handlerName;
    }

    private string MakeUniqueScriptMethodName(string preferred)
    {
        string safe = ReportScriptInspector.SanitizeIdentifier(preferred).TrimEnd('_');
        if (string.IsNullOrWhiteSpace(safe)) safe = "ScriptHandler";
        HashSet<string> existing = GetScriptAnalysis().Methods.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        if (!existing.Contains(safe)) return safe;
        for (int index = 2; index < 1000; index++)
        {
            string candidate = $"{safe}_{index}";
            if (!existing.Contains(candidate)) return candidate;
        }
        return $"{safe}_{Guid.NewGuid():N}";
    }

    private string? ResolveSuggestedFieldPath(ReportComponent? component)
    {
        if (component is CheckBoxObject { Expression: { Length: > 0 } expr })
        {
            string trimmed = expr.Trim().Trim('[', ']');
            if (trimmed.Contains('.', StringComparison.Ordinal)) return trimmed;
        }
        return GetAvailableQualifiedFields().FirstOrDefault();
    }

    private string? FindSiblingCheckBoxName(ReportComponent current)
    {
        foreach (ReportComponent candidate in Report.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components))
        {
            if (candidate is CheckBoxObject box && !ReferenceEquals(box, current) && !string.IsNullOrWhiteSpace(box.Name))
                return box.Name;
            if (candidate is TableObject table)
            {
                foreach (CheckBoxObject cellBox in table.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Components).OfType<CheckBoxObject>())
                    if (!ReferenceEquals(cellBox, current) && !string.IsNullOrWhiteSpace(cellBox.Name)) return cellBox.Name;
            }
        }
        return null;
    }

    private bool TrySelectComponentById(ReportBand band, string targetId)
    {
        foreach (ReportComponent component in band.Components)
        {
            if (component.Id == targetId)
            {
                SelectComponent(component);
                return true;
            }
            if (component is ContainerObject container && TrySelectInsideContainer(container, targetId)) return true;
            if (component is TableObject table)
            {
                foreach (TableCell cell in table.Rows.SelectMany(r => r.Cells))
                {
                    if (cell.Components.FirstOrDefault(c => c.Id == targetId) is { } cellChild)
                    {
                        SelectCellObject(table, cell, cellChild);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private bool TrySelectInsideContainer(ContainerObject container, string targetId)
    {
        foreach (ReportComponent child in container.Components)
        {
            if (child.Id == targetId)
            {
                SelectComponent(child);
                return true;
            }
            if (child is ContainerObject nested && TrySelectInsideContainer(nested, targetId)) return true;
        }
        return false;
    }
}

using ArtsReport.Core;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>提供功能区对单选或多选组件执行统一文本外观编辑的命令。</summary>
public sealed partial class DesignerState
{
    /// <summary>获取当前是否存在可应用字体外观的组件。</summary>
    public bool CanFormatSelection => _selectedComponents.Count > 0;

    /// <summary>获取当前选择中可应用文本对齐的文本组件数量。</summary>
    public int SelectedTextObjectCount => SelectedCellObject switch
    {
        TextObject => 1,
        null => SelectedTableCell is not null ? SelectedTableCells.Count : _selectedComponents.Count(component => component is TextObject),
        _ => 0,
    };

    /// <summary>获取当前编辑目标的水平文本对齐方式；无可用文本选区时返回空。</summary>
    public TextHorizontalAlignment? SelectedTextHorizontalAlignment => SelectedCellObject switch
    {
        TextObject child => child.HorizontalAlignment,
        null when SelectedTableCell is not null => SelectedTableCell.HorizontalAlignment,
        null when SelectedComponent is TextObject text => text.HorizontalAlignment,
        null => _selectedComponents.OfType<TextObject>().FirstOrDefault()?.HorizontalAlignment,
        _ => null,
    };

    /// <summary>获取当前编辑目标的垂直文本对齐方式；无可用文本选区时返回空。</summary>
    public TextVerticalAlignment? SelectedTextVerticalAlignment => SelectedCellObject switch
    {
        TextObject child => child.VerticalAlignment,
        null when SelectedTableCell is not null => SelectedTableCell.VerticalAlignment,
        null when SelectedComponent is TextObject text => text.VerticalAlignment,
        null => _selectedComponents.OfType<TextObject>().FirstOrDefault()?.VerticalAlignment,
        _ => null,
    };

    /// <summary>获取功能区应显示的当前字体族覆盖值。</summary>
    public string? SelectedFontFamily => SelectedCellObject is { } child ? child.FontFamily : SelectedTableCell?.FontFamily ?? SelectedComponent?.FontFamily;

    /// <summary>获取功能区应显示的当前字号覆盖值。</summary>
    public double? SelectedFontSize => SelectedCellObject is { } child ? child.FontSize : SelectedTableCell?.FontSize ?? SelectedComponent?.FontSize;

    /// <summary>获取功能区应显示的当前前景色覆盖值。</summary>
    public string? SelectedForeground => SelectedCellObject is { } child ? child.Foreground : SelectedTableCell?.Foreground ?? (SelectedComponent as LineObject)?.Color ?? SelectedComponent?.Foreground;

    /// <summary>获取功能区应显示的当前背景色覆盖值。</summary>
    public string? SelectedBackground => SelectedCellObject is { } child ? child.Background : SelectedTableCell?.Background ?? SelectedComponent?.Background;

    /// <summary>按模板中的引用查找命名样式，功能区、建样式和画布共用相同的名称规则。</summary>
    /// <param name="component">当前组件，未选择时可为空。</param>
    /// <param name="styles">当前模板的样式表。</param>
    /// <returns>名称匹配的样式，未指定或未找到时为空。</returns>
    internal static ReportStyle? FindComponentStyle(ReportComponent? component, IEnumerable<ReportStyle> styles)
        => component is null || string.IsNullOrWhiteSpace(component.StyleName) ? null
            : styles.FirstOrDefault(style => string.Equals(style.Name, component.StyleName, StringComparison.OrdinalIgnoreCase));

    /// <summary>仅普通文本使用命名样式补齐省略的字体属性，表格等编辑目标沿用自己的继承链。</summary>
    private ReportStyle? SelectedTextFont => (SelectedCellObject ?? SelectedComponent) is TextObject text and not (CellularTextObject or ZipCodeObject)
        && FindComponentStyle(text, Report.Styles) is { ApplyFont: true } font ? font : null;

    /// <summary>在功能区的继承项标出所用字体，不把继承值变为固定覆盖。</summary>
    internal string InheritedFontLabel => SelectedTextFont is { } font ? $"继承 ({font.FontFamily})" : "继承";

    /// <summary>未覆盖字号时显示命名样式的磅值，提示文本不写入组件。</summary>
    internal string InheritedFontSizeLabel => SelectedTextFont is { } font
        ? font.FontSize.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "字号";

    /// <summary>获取功能区当前编辑目标的有效字重，显式关闭优先于命名样式。</summary>
    public bool SelectedBold => (SelectedCellObject is { } child ? child.Bold : SelectedTableCell?.Bold ?? SelectedComponent?.Bold) ?? SelectedTextFont?.Bold ?? false;

    /// <summary>获取功能区当前编辑目标的有效斜体状态，显式关闭优先于命名样式。</summary>
    public bool SelectedItalic => (SelectedCellObject is { } child ? child.Italic : SelectedTableCell?.Italic ?? SelectedComponent?.Italic) ?? SelectedTextFont?.Italic ?? false;

    /// <summary>下划线仅作用于普通文本。混合选区忽略分格、邮编、表格和其他非文本组件。</summary>
    private IEnumerable<TextObject> UnderlineTargets => SelectedCellObject switch
    {
        TextObject child and not (CellularTextObject or ZipCodeObject) => [child],
        null when SelectedTableCell is null => _selectedComponents.OfType<TextObject>().Where(text => text is not (CellularTextObject or ZipCodeObject)),
        _ => [],
    };

    /// <summary>活动单元格优先于组件选区，未提供单元格下划线命令时保持禁用。</summary>
    public bool CanUnderlineSelection => UnderlineTargets.Any();

    /// <summary>全部可编辑文字都带下划线时点亮按钮，混合状态下首次单击统一打开。</summary>
    public bool SelectedUnderline => CanUnderlineSelection && UnderlineTargets.All(text => text.ResolveUnderline(FindComponentStyle(text, Report.Styles)));

    /// <summary>切换选中普通文本的逐行下划线，整批只产生一次撤销记录，空选区不修改模板。</summary>
    public void ToggleSelectedUnderline()
    {
        if (!CanUnderlineSelection) return;
        bool target = !SelectedUnderline;
        CaptureEditSnapshot();
        foreach (TextObject text in UnderlineTargets)
        {
            bool inherited = FindComponentStyle(text, Report.Styles) is { ApplyFont: true, Underline: true };
            text.Underline = target && !inherited;
            text.SuppressStyleUnderline = !target && inherited;
        }
        MarkChanged();
    }

    /// <summary>批量设置所选组件的字体族；空值表示恢复样式继承。</summary>
    /// <param name="fontFamily">字体族名称。</param>
    public void SetSelectedFontFamily(string? fontFamily)
    {
        string? value = string.IsNullOrWhiteSpace(fontFamily) ? null : fontFamily.Trim();
        UpdateSelectedAppearance(component => component.FontFamily = value, cell => cell.FontFamily = value);
    }

    /// <summary>批量设置所选组件字号，并限制在设计器支持的安全范围内。</summary>
    /// <param name="fontSize">字号，单位为磅。</param>
    public void SetSelectedFontSize(double fontSize)
    {
        if (!double.IsFinite(fontSize)) return;
        double value = Math.Clamp(fontSize, 1, 200);
        UpdateSelectedAppearance(component => component.FontSize = value, cell => cell.FontSize = value);
    }

    /// <summary>批量设置所选组件前景色；空值表示恢复样式继承。</summary>
    /// <param name="color">CSS/FRX 颜色字符串。</param>
    public void SetSelectedForeground(string? color)
    {
        string? value = NormalizeOptionalAppearanceValue(color);
        UpdateSelectedAppearance(component =>
        {
            if (component is LineObject line) line.Color = value ?? "#000000";
            else component.Foreground = value;
        }, cell => cell.Foreground = value);
    }

    /// <summary>批量设置所选组件背景色；空值表示透明或继承。</summary>
    /// <param name="color">CSS/FRX 颜色字符串。</param>
    public void SetSelectedBackground(string? color)
    {
        string? value = NormalizeOptionalAppearanceValue(color);
        UpdateSelectedAppearance(component => component.Background = value, cell => cell.Background = value);
    }

    /// <summary>设置选区边框；表格当前格存在时只修改所选逻辑单元格，每次命令均可单步撤销。</summary>
    /// <param name="lines">要显示的边线组合。</param>
    public void SetSelectedBorderLines(ReportBorderLines lines)
    {
        if ((lines & ~ReportBorderLines.All) != 0) return;
        UpdateSelectedAppearance(component => component.BorderLines = lines, cell => cell.BorderLines = lines);
    }

    /// <summary>批量设置组件或表格选区的边框颜色，复用外观命令的撤销与通知入口。</summary>
    /// <param name="color">非空颜色字符串。</param>
    public void SetSelectedBorderColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return;
        string value = color.Trim();
        UpdateSelectedAppearance(component =>
        {
            if (component is LineObject line) line.Color = value;
            else component.BorderColor = value;
        }, cell => cell.BorderColor = value);
    }

    /// <summary>按照主选组件当前状态切换所选组件粗体。</summary>
    public void ToggleSelectedBold()
    {
        bool target = !SelectedBold;
        UpdateSelectedAppearance(component => component.Bold = target, cell => cell.Bold = target);
    }

    /// <summary>按照主选组件当前状态切换所选组件斜体。</summary>
    public void ToggleSelectedItalic()
    {
        bool target = !SelectedItalic;
        UpdateSelectedAppearance(component => component.Italic = target, cell => cell.Italic = target);
    }

    /// <summary>批量设置选择中的文本组件水平对齐方式，非文本组件保持不变。</summary>
    /// <param name="alignment">水平对齐方式。</param>
    public void SetSelectedTextHorizontalAlignment(TextHorizontalAlignment alignment)
    {
        if (SelectedTableCell is not null && SelectedCellObject is null)
        {
            UpdateSelectedTableCells(cell => cell.HorizontalAlignment = alignment);
            return;
        }
        UpdateSelectedTextObjects(text => text.HorizontalAlignment = alignment);
    }

    /// <summary>批量设置选择中的文本组件垂直对齐方式，非文本组件保持不变。</summary>
    /// <param name="alignment">垂直对齐方式。</param>
    public void SetSelectedTextVerticalAlignment(TextVerticalAlignment alignment)
    {
        if (SelectedTableCell is not null && SelectedCellObject is null)
        {
            UpdateSelectedTableCells(cell => cell.VerticalAlignment = alignment);
            return;
        }
        UpdateSelectedTextObjects(text => text.VerticalAlignment = alignment);
    }

    /// <summary>为所选单元格设置数值显示，启用时替换日期/自定义策略；批量共用一个撤销，不改变Excel格式。</summary>
    /// <param name="format">合法显示配置；空表示恢复默认。每格获取独立副本。</param>
    public void SetSelectedTableCellNumberFormat(ReportNumberFormat? format)
    {
        if (format?.GetValidationError() is string error) throw new ArgumentException(error, nameof(format));
        UpdateSelectedTableCells(cell => { cell.NumberFormat = CloneNumberFormat(format); if (format is not null) cell.ValueFormat = null; });
    }

    /// <summary>所选单元格批量替换值显示策略，各格副本独立且共用一次撤销；保留正文及Excel格式。</summary>
    /// <param name="format">合法显示配置；空只清除日期/自定义策略。</param>
    public void SetSelectedTableCellValueFormat(ReportValueFormat? format)
    {
        if (format?.GetValidationError() is string error) throw new ArgumentException(error, nameof(format));
        UpdateSelectedTableCells(cell => { cell.ValueFormat = CloneValueFormat(format); if (format is not null) cell.NumberFormat = null; });
    }

    private void UpdateSelectedAppearance(Action<ReportComponent> updateComponent, Action<TableCell> updateCell)
    {
        if (SelectedCellObject is { } child)
        {
            EditCellObject(child, () => updateComponent(child));
            return;
        }
        if (SelectedTableCell is not null)
        {
            UpdateSelectedTableCells(updateCell);
            return;
        }
        if (_selectedComponents.Count == 0) return;
        CaptureEditSnapshot();
        foreach (ReportComponent component in _selectedComponents) updateComponent(component);
        MarkChanged();
    }

    /// <summary>对当前逻辑矩形中的每个单元格执行一次批量修改，并合并为一个撤销步骤。</summary>
    private void UpdateSelectedTableCells(Action<TableCell> update)
    {
        TableCell[] cells = SelectedTableCells.ToArray();
        if (cells.Length == 0) return;
        CaptureEditSnapshot();
        foreach (TableCell cell in cells) update(cell);
        MarkChanged();
    }

    private void UpdateSelectedTextObjects(Action<TextObject> update)
    {
        if (SelectedCellObject is TextObject child)
        {
            EditCellObject(child, () => update(child));
            return;
        }
        TextObject[] texts = _selectedComponents.OfType<TextObject>().ToArray();
        if (texts.Length == 0) return;
        CaptureEditSnapshot();
        foreach (TextObject text in texts) update(text);
        MarkChanged();
    }

    private static string? NormalizeOptionalAppearanceValue(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

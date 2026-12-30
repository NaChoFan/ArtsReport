using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>只对确定的折行布局启用公共分页器，负间距、非有限值或其他布局继续按原策略诊断。</summary>
    /// <param name="source">高级矩阵源节点。</param>
    /// <returns>声明了有效的折行方式及物理间距时为真。</returns>
    private static bool IsWrappedAdvanced(XElement source) => GetString(source, "Layout") == "Wrapped"
        && GetDouble(source, "WrappedGap", 0) is >= 0 and < double.PositiveInfinity;

    /// <summary>只在原型已物化字体和边框、标题有明确底色时使用显式外观。正文没有填充时按原生透明背景处理。</summary>
    /// <param name="source">带主题名称的原型。</param>
    /// <returns>所有具有可见正文的单元格都给出了排版及色彩时为真。</returns>
    private static bool HasExplicitAdvancedStyle(XElement source)
    {
        var header = source.Element("TableRow");
        return header is not null && header.Elements("TableCell").Any(cell => cell.Attribute("Fill.Color") is not null)
            && source.Descendants("TableCell").Where(cell => !string.IsNullOrWhiteSpace(GetString(cell, "Text")))
                .All(cell => cell.Attribute("Font") is not null && cell.Attribute("Border.Lines") is not null
                    && (cell.Attribute("Fill.Color") is not null || cell.Parent != header && cell.Attribute("Border.Color") is not null));
    }

    /// <summary>在压缩或扩展原型前校验缺省宽高。缺失尺寸必须能由矩阵总宽高与原生默认尺寸共同证实。</summary>
    /// <param name="grid">仅供投影的独立网格。</param>
    private static void ResolveAdvancedRoleDefaults(XElement grid)
    {
        foreach (var (element, name, fallback) in new[] { ("TableColumn", "Width", 66.15), ("TableRow", "Height", 18.9) })
        {
            var roles = grid.Elements(element).ToArray();
            double dimension = GetDouble(grid, name, 0);
            if (!double.IsFinite(dimension) || dimension <= 0 || Math.Abs(roles.Sum(role => GetDouble(role, name, fallback)) - dimension) > .01) continue;
            foreach (var role in roles.Where(role => role.Attribute(name) is null)) role.SetAttributeValue(name, fallback);
        }
    }

    /// <summary>高级矩阵自动尺寸逐角色生效。仅接受内部生成、各角色提供可信设计基线、内容均可由公共测量器处理的投影。</summary>
    /// <param name="grid">普通投影矩阵节点，原生输入不能直接附加内部注解。</param>
    /// <returns>已具备真实列宽、行高和文字度量所需信息时为真。</returns>
    private static bool HasMeasuredAdvancedGrid(XElement grid)
    {
        if (grid.Annotation<MatrixAdvancedOptions>() is null || grid.Element("TableColumn") is null || grid.Element("TableRow") is null
            || grid.Attribute("Layout") is not null && !IsWrappedAdvanced(grid)) return false;
        return grid.Elements("TableColumn").All(column => IsMeasuredRole(column, "Width")
                && column.Attributes().All(attribute => attribute.Name.LocalName is "Name" or "Width" or "AutoSize" or "MinWidth" or "MaxWidth"))
            && grid.Elements("TableRow").All(row => IsMeasuredRole(row, "Height")
                && row.Elements("TableCell").All(cell => !cell.HasElements &&
                    (!GetBool(row, "AutoSize", false) || cell.Attribute("Font") is not null || string.IsNullOrWhiteSpace(GetString(cell, "Text")))));
    }

    /// <summary>将两层行、一层列的受限标题按钮绑定到预览会话，排序和折叠不改业务源及保存内容。</summary>
    /// <param name="source">含按钮和描述符的原始矩阵。</param>
    /// <param name="options">导入策略及诊断集合。</param>
    /// <returns>映射成功时返回可交互矩阵。无反向绑定或未识别的按钮仍交原导入器诊断。</returns>
    private static MatrixObject? TryProjectAdvancedControls(XElement source, ReportLoadOptions options)
    {
        var rows = source.Element("Rows")!.Elements().ToArray();
        var columns = source.Element("Columns")!.Elements().ToArray();
        var buttons = source.Descendants().Where(node => node.Name.LocalName is "MatrixSortButton" or "MatrixCollapseButton").ToArray();
        if (buttons.Length == 0 || rows.Length != 2 || columns.Length != 2 || columns.Any(item => item.HasElements)
            || rows[0].Element("Descriptor") is not { } detail || rows[0].Elements().Count() > 2
            || rows[1].HasElements || !ValidAdvancedButtons(source, buttons)) return null;
        var grid = source.Elements("TableRow").ToArray();
        bool stepped = GetBool(rows[0], "Stepped", false);
        int left = stepped ? 1 : 2;
        if (grid.Length != 4 || grid.Any(row => row.Elements("TableCell").Count() != left + 2)) return null;
        foreach (var button in buttons)
        {
            var cell = button.Parent!;
            int row = Array.IndexOf(grid, cell.Parent);
            int col = cell.ElementsBeforeSelf("TableCell").Count();
            if (row < 0 || row > 0 && col >= left) return null;
        }
        var projected = new XElement(source);
        ResolveAdvancedRoleDefaults(projected);
        RemoveAdvancedControls(projected);
        var matrix = MapProjectedAdvancedMatrix(source, projected, options);
        if (matrix is null) return null;
        matrix.Advanced ??= new MatrixAdvancedOptions();
        matrix.Advanced.AllowRowCollapse = detail.Attribute("VisibleToggledBy") is not null;
        matrix.Advanced.AllowColumnCollapse = columns[0].Attribute("VisibleToggledBy") is not null;
        matrix.Advanced.AllowSort = buttons.Any(button => button.Name == "MatrixSortButton");
        matrix.HorizontalPagination = true;
        return matrix;
    }

    /// <summary>只接受具名、停靠在标题单元格中的无脚本按钮。每个折叠源必须有且仅有一个轴描述符反向指向它。</summary>
    /// <param name="source">原始矩阵。</param>
    /// <param name="buttons">待验证的标题按钮。</param>
    /// <returns>所有外观与引用都属于支持的交互集合时为真。</returns>
    private static bool ValidAdvancedButtons(XElement source, XElement[] buttons)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var button in buttons)
        {
            if (button.HasElements || button.Parent?.Name != "TableCell" || GetString(button, "Name") is not { Length: > 0 } name
                || !names.Add(name) || GetString(button, "Dock") is not ("Left" or "Right")
                || button.Attributes().Any(attr => attr.Name.LocalName is not ("Name" or "Left" or "Top" or "Width" or "Height" or "Dock"
                    or "Symbol" or "SymbolSize" or "InactiveSortColor" or "Border.Color" or "Border.Lines" or "ShowCollapseExpandMenu"))) return false;
            if (button.Name == "MatrixCollapseButton"
                && source.Descendants("Descriptor").Count(item => GetString(item, "VisibleToggledBy") == name) != 1) return false;
        }
        return source.Descendants("Descriptor").All(item =>
            (GetString(item, "VisibleToggledBy") is not { } collapse || buttons.Any(b => b.Name == "MatrixCollapseButton" && GetString(b, "Name") == collapse))
            && (GetString(item, "SortToggledBy") is not { } sort || buttons.Any(b => b.Name == "MatrixSortButton" && GetString(b, "Name") == sort)
                || source.Parent?.Elements("MatrixSortButton").Any(b => GetString(b, "Name") == sort && IsAdvancedSortButton(b)) == true));
    }

    /// <summary>在已检查的工作副本中移除改由高级选项保存的交互标记，不触及用户的原始模板。</summary>
    /// <param name="grid">经过完整结构核实的临时矩阵。</param>
    private static void RemoveAdvancedControls(XElement grid)
    {
        grid.Descendants().Where(node => node.Name.LocalName is "MatrixSortButton" or "MatrixCollapseButton").Remove();
        grid.Descendants("Descriptor").Attributes().Where(attr => attr.Name.LocalName is "VisibleToggledBy" or "SortToggledBy").Remove();
    }
}

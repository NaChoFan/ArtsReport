using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    /// <summary>
    /// 将毫米浮点值格式化为无精度噪声的展示文本，最多保留四位小数并去除无效尾零。
    /// 供组件位置大小、报表带高度、页边距、内留白等界面输入框和状态栏共用。
    /// </summary>
    /// <param name="value">原始毫米数值。</param>
    /// <returns>适合浏览器数值控件和界面标签显示的文本。</returns>
    internal static string FormatMillimeters(double value)
    {
        if (!double.IsFinite(value)) return value.ToString(CultureInfo.InvariantCulture);
        double rounded = Math.Round(value, 4, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0;
        return rounded.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 提交主选组件的一项精确毫米值。只校验正在编辑的轴，避免修改细线坐标时放大旧尺寸，
    /// 或修改宽度时把已有表格挪到别处。拒绝越界输入和无效尺寸，不写入撤销记录。
    /// </summary>
    /// <param name="property">左、上、宽、高对应的组件属性名。</param>
    /// <param name="value">用户确认的毫米值，不经过拖动时的网格吸附。</param>
    /// <returns>校验错误提示，无需更改或提交成功时返回空。</returns>
    internal string? UpdateSelectedMeasurement(string property, double value)
    {
        if ((SelectedCellObject ?? SelectedComponent) is not { IsLocked: false } component || SelectedPage is null || SelectedBand is null) return null;
        ContainerObject? owner = FindOwningContainer(component);
        double width = owner?.Width ?? SelectedPage.Settings.Width;
        double height = owner?.Height ?? SelectedBand.Height;
        bool wideTable = SupportsHorizontalDesignOverflow(component, owner);
        if (SelectedCellObject is not null && SelectedComponent is TableObject parent && SelectedTableCell is { } cell)
        {
            if (!CanApplyConditionDraft(Report, parent, cell)) return null;
            (width, height) = GetCellObjectArea(parent, cell);
        }
        (double current, double maximum) = property switch
        {
            nameof(ReportComponent.Left) => (component.Left, width - (wideTable ? 5 : component.Width)),
            nameof(ReportComponent.Top) => (component.Top, height - component.Height),
            nameof(ReportComponent.Width) => (component.Width, wideTable ? double.MaxValue : width - component.Left),
            nameof(ReportComponent.Height) => (component.Height, height - component.Top),
            _ => throw new ArgumentOutOfRangeException(nameof(property), "只支持编辑组件的位置与大小。"),
        };

        if (value == current) return null;
        if (!double.IsFinite(value)) return "请输入有限的毫米数。";
        if (component is LineObject)
        {
            bool horizontal = property is nameof(ReportComponent.Left) or nameof(ReportComponent.Width);
            bool displacement = property is nameof(ReportComponent.Width) or nameof(ReportComponent.Height);
            double origin = displacement ? (horizontal ? component.Left : component.Top) : value;
            double delta = displacement ? value : (horizontal ? component.Width : component.Height);
            double limit = horizontal ? width : height;
            if (origin < 0 || origin > limit || origin + delta < 0 || origin + delta > limit)
                return $"直线两端须在 0 至 {limit:0.###} mm 内。";
            if (displacement && delta == 0 && (horizontal ? component.Height : component.Width) == 0)
                return "直线宽和高不能同时为零。";
        }
        else if (value < 0) return "请输入非负的毫米数。";
        else if (property is nameof(ReportComponent.Width) or nameof(ReportComponent.Height) && value == 0)
            return "尺寸须大于 0 mm。";
        if (property == nameof(ReportComponent.Height) && component is TableObject && value < 4)
            return "表格高度不能小于 4 mm。";
        if (value > maximum)
            return maximum <= 0 ? "当前位置没有足够空间。" : $"超出可用范围，最大 {maximum:0.###} mm。";

        // 属性输入只提交当前字段。整框缩放会同时归一化四个属性，无法保留导入模板的细线和超宽表。
        CaptureEditSnapshot();
        switch (property)
        {
            case nameof(ReportComponent.Left): component.Left = value; break;
            case nameof(ReportComponent.Top): component.Top = value; break;
            case nameof(ReportComponent.Width): component.Width = value; break;
            case nameof(ReportComponent.Height):
                if (component is TableObject table) RescaleTableRows(table, value);
                component.Height = value;
                break;
        }
        MarkChanged();
        return null;
    }

    /// <summary>移动直线的一端，按拖动开始时的方向识别固定端。经过固定端后可反向延伸，不改变线帽归属。</summary>
    /// <param name="line">正在编辑的直线。</param>
    /// <param name="start">按下时的起点及带符号位移，单位为毫米。</param>
    /// <param name="change">画布增量与当前容器尺寸，单位为毫米。</param>
    /// <param name="handle">按下时的物理控制柄。</param>
    private void ResizeLine(LineObject line, LayoutRectangle start, (double Dx, double Dy, double Width, double Height) change, ComponentResizeHandle handle)
    {
        bool movingX = handle is not (ComponentResizeHandle.Top or ComponentResizeHandle.Bottom);
        bool movingY = handle is not (ComponentResizeHandle.Left or ComponentResizeHandle.Right);
        bool left = handle is ComponentResizeHandle.Left or ComponentResizeHandle.TopLeft or ComponentResizeHandle.BottomLeft;
        bool top = handle is ComponentResizeHandle.Top or ComponentResizeHandle.TopLeft or ComponentResizeHandle.TopRight;
        bool moveOriginX = left != (start.Width < 0);
        bool moveOriginY = top != (start.Height < 0);
        double x1 = start.Left, x2 = start.Right, y1 = start.Top, y2 = start.Bottom;
        if (movingX && change.Dx != 0 && (line.Diagonal || start.Width != 0))
        {
            double x = (moveOriginX ? x1 : x2) + change.Dx;
            x = Math.Clamp(IsGridSnapEnabled ? SnapToGrid(x) : x, 0, change.Width);
            if (moveOriginX) x1 = x; else x2 = x;
        }
        if (movingY && change.Dy != 0 && (line.Diagonal || start.Height != 0))
        {
            double y = (moveOriginY ? y1 : y2) + change.Dy;
            y = Math.Clamp(IsGridSnapEnabled ? SnapToGrid(y) : y, 0, change.Height);
            if (moveOriginY) y1 = y; else y2 = y;
        }
        if (x1 == x2 && y1 == y2) return;
        (line.Left, line.Top, line.Width, line.Height) = (x1, y1, x2 - x1, y2 - y1);
    }

    /// <summary>按两端的实际范围约束位置，保留有符号位移。复制和对齐靠近边缘时只平移，不把反向直线压扁。</summary>
    /// <param name="line">目标线条。</param>
    /// <param name="requested">期望的起点和位移，单位为毫米。</param>
    /// <param name="width">父容器有效宽度。</param>
    /// <param name="height">父容器有效高度。</param>
    private static void ApplyLineBounds(LineObject line, LayoutRectangle requested, double width, double height)
    {
        if (!double.IsFinite(requested.Left) || !double.IsFinite(requested.Top)
            || !double.IsFinite(requested.Width) || !double.IsFinite(requested.Height)) return;
        double dx = Math.Clamp(requested.Width, -width, width);
        double dy = Math.Clamp(requested.Height, -height, height);
        if (dx == 0 && dy == 0) return;
        line.Left = Math.Clamp(requested.Left, -Math.Min(dx, 0), width - Math.Max(dx, 0));
        line.Top = Math.Clamp(requested.Top, -Math.Min(dy, 0), height - Math.Max(dy, 0));
        line.Width = dx;
        line.Height = dy;
    }
}

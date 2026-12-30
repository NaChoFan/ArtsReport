using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>表示矩阵的无斜纹玻璃高光。模板保留可移植的双层 CSS 背景，布局把它拆成底色和上半格的白色透明覆盖层。</summary>
public static class MatrixGlassFill
{
    private const string Prefix = "linear-gradient(rgb(255 255 255 / ";
    private const string Suffix = ") 50%, transparent 50%), ";
    private const string Hatch = "repeating-linear-gradient(135deg, transparent 0 1.414px, #ffffff28 1.414px 2.828px), ";

    /// <summary>构造上半格高光及全格斜纹。斜纹以四像素周期、四十级白色透明度覆盖纯色底层。</summary>
    /// <param name="color">六位底色。</param>
    /// <param name="blend">上半格白色高光比例。</param>
    /// <returns>保存到背景字段的完整定义。</returns>
    public static string CreateHatched(string color, double blend)
    {
        string background = Create(color, blend);
        return background.Insert(background.Length - 7, Hatch);
    }

    /// <summary>检查背景是否包含受支持的固定斜纹。</summary>
    /// <param name="value">角色背景。</param>
    /// <returns>合法的玻璃斜纹返回真。</returns>
    public static bool HasHatch(string? value) => value?.Contains(Hatch, StringComparison.Ordinal) == true && TryRead(value, out _, out _);

    /// <summary>将经过验证的六位底色和白色混合比例写入现有背景字段，不依赖特定展示端的渐变画刷。</summary>
    /// <param name="color">带井号的六位 RGB 颜色。</param>
    /// <param name="blend">白色混合比例，范围为零到一。</param>
    /// <returns>可往返保存的背景定义。</returns>
    public static string Create(string color, double blend)
    {
        if (!IsRgb(color)) throw new ArgumentException("玻璃底色需要六位 RGB 颜色。", nameof(color));
        if (!double.IsFinite(blend) || blend is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(blend));
        return Prefix + blend.ToString("R", CultureInfo.InvariantCulture) + Suffix + color;
    }

    /// <summary>只识别本模块定义的上半格白色高光，阻止任意 CSS 或非法颜色进入布局绘制。</summary>
    /// <param name="value">角色格保存的背景。</param>
    /// <param name="color">识别成功时为不透明底色，否则为空字符串。</param>
    /// <param name="blend">识别成功时为白色覆盖比例。</param>
    /// <returns>结构、数值和颜色均符合约束时返回真。</returns>
    public static bool TryRead(string? value, out string color, out double blend)
    {
        color = "";
        blend = 0;
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        int end = value.IndexOf(Suffix, Prefix.Length, StringComparison.Ordinal);
        if (end < 0 || !double.TryParse(value.AsSpan(Prefix.Length, end - Prefix.Length), NumberStyles.Float,
            CultureInfo.InvariantCulture, out blend) || !double.IsFinite(blend) || blend is < 0 or > 1) return false;
        color = value[(end + Suffix.Length)..];
        if (color.StartsWith(Hatch, StringComparison.Ordinal)) color = color[Hatch.Length..];
        return IsRgb(color);
    }

    /// <summary>验证底色，透明底色和命名颜色须先由来源格式的颜色转换器处理。</summary>
    /// <param name="color">待检查的颜色。</param>
    /// <returns>仅可直接被所有输出端读取的六位 RGB 值返回真。</returns>
    private static bool IsRgb(string color) => color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    /// <summary>使用最终的物理行列尺寸定位上半格高光，生成统一的透明背景对象。表头重复时随表格一起复制。</summary>
    /// <param name="table">已完成合并、尺寸和格式解析的矩阵。</param>
    /// <param name="width">输出矩形的实际毫米宽度。</param>
    /// <param name="token">大表取消令牌。</param>
    internal static void Apply(TableLayoutContent table, double width, CancellationToken token)
    {
        if (!table.Rows.Any(row => row.Cells.Any(cell => cell.Background?.StartsWith(Prefix, StringComparison.Ordinal) == true))) return;
        var widths = table.ResolveColumnWidths(width);
        var positions = TableLayoutPositioner.PlaceCells(table, widths.Count, token);
        for (int row = 0; row < positions.Count; row++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (cell, column) in positions[row])
            {
                if (cell.Background?.StartsWith(Prefix, StringComparison.Ordinal) != true) continue;
                if (!TryRead(cell.Background, out var color, out double blend))
                    throw new ReportLayoutException("矩阵玻璃高光需要合法的六位底色和零到一之间的混合比例。");
                bool hatch = HasHatch(cell.Background);
                cell.Background = color;
                if (blend == 0 && !hatch) continue;
                var span = widths.Skip(column).Take(cell.ColumnSpan).Sum();
                var height = table.Rows.Skip(row).Take(cell.RowSpan).Sum(item => item.Height);
                double inset = cell.BorderLines is null or ReportBorderLines.None ? 0 : (cell.BorderWidth ?? 1) / 3.78 / 2;
                if (span <= 2 * inset || height <= 2 * inset) continue;
                var layer = new LayoutComponent
                {
                    SourceName = $"Glass{row + 1}_{column + 1}",
                    ComponentKind = nameof(TextObject),
                    Content = new TextLayoutContent(),
                    Bounds = new(inset, inset, span - 2 * inset, height / 2 - inset),
                    Background = $"#{(int)(blend * 255):X2}FFFFFF",
                };
                if (blend > 0) cell.Components = [layer, .. cell.Components];
                if (hatch)
                {
                    // 四行相位按 (x+y)%4 轮换，余数 2、3 的白色像素透明度为 40/255，其他像素透明。
                    var texture = new LayoutComponent
                    {
                        SourceName = $"Hatch{row + 1}_{column + 1}",
                        ComponentKind = nameof(PictureObject), Background = "#00000000",
                        Bounds = new(inset, inset, span - 2 * inset, height - 2 * inset),
                        Content = new PictureLayoutContent
                        {
                            SourceKind = PictureSourceKind.Base64, Tile = true,
                            Source = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAXSURBVBhXY2CAgv///2uAMAEOTACZDQBh1RkpW8MgxQAAAABJRU5ErkJggg==",
                        },
                    };
                    cell.Components = [texture, .. cell.Components];
                }
            }
        }
    }
}

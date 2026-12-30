using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace ArtsReport.Imaging;

/// <summary>仅接收带视口的静态 SVG 路径和分组。浏览器使用清理后的 XML，位图输出使用同一图元树。</summary>
internal static class EmbeddedSvgImage
{
    // 仅处理项目规范化的 UTF-8 地址，不改变宿主普通 SVG 地址既有的浏览器直显行为。
    internal const string Prefix = "data:image/svg+xml;charset=utf-8;base64,";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    /// <summary>规范化内嵌图，剥离旧版 SVG 常用的外部 DTD 声明，既不解析也不传给浏览器。</summary>
    /// <param name="encoded">SvgData 属性中的裸 Base64 字符串。</param>
    /// <returns>只含已验证的静态 SVG 根节点及子树的 Base64。</returns>
    /// <exception cref="InvalidDataException">格式无效、资源超限或使用了未支持的图元。</exception>
    internal static string Normalize(string encoded) => Encode(Read(encoded));

    /// <summary>按运行平台准备已验证的路径图。浏览器使用内置图像解码，不装载 Skia 原生库。</summary>
    /// <param name="encoded">去掉媒体头的 SVG 数据。</param>
    /// <returns>可直接交给图片输出器的内嵌地址。</returns>
    /// <exception cref="InvalidDataException">输入不在允许的静态子集内。</exception>
    internal static string ForOutput(string encoded)
    {
        XElement root = Read(encoded);
        return OperatingSystem.IsBrowser() ? Prefix + Encode(root) : Rasterize(root);
    }

    /// <summary>将白名单过滤后的 XML 序列化为 UTF-8，不保留处理指令和文档头。</summary>
    /// <param name="root">经过完整校验的根元素。</param>
    /// <returns>不含 MIME 前缀的 Base64。</returns>
    private static string Encode(XElement root) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting)));

    /// <summary>从内存读取单张图。限制总字节、节点数、嵌套深度和路径规模，拒绝未知命名空间与活动内容。</summary>
    /// <param name="encoded">单张图的 Base64，最多 1 MiB 文本。</param>
    /// <returns>只含 svg、g 和 path 的图形树。</returns>
    private static XElement Read(string encoded)
    {
        if (encoded.Length is 0 or > 1_048_576) throw new InvalidDataException("SVG 数据为空或超限。");
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(encoded), writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true,
                IgnoreProcessingInstructions = true, IgnoreWhitespace = true, MaxCharactersInDocument = 1_048_576,
            });
            XElement root = XElement.Load(reader);
            if (root.Name != Svg + "svg" || !root.Descendants(Svg + "path").Any())
                throw new InvalidDataException("需要包含路径的 SVG 文档。");
            float[] view = Numbers((string?)root.Attribute("viewBox") ?? "", 4);
            if (view[2] < 1 || view[3] < 1) throw new InvalidDataException("SVG 视口无效。");
            int count = 0;
            foreach (XElement node in root.DescendantsAndSelf())
            {
                if (++count > 4096 || node.Ancestors().Take(33).Count() > 32 ||
                    (node != root && node.Name != Svg + "g" && node.Name != Svg + "path") ||
                    node.Nodes().Any(item => item is not XElement) || node.Parent?.Name == Svg + "path")
                    throw new InvalidDataException("SVG 只能包含有界的静态分组和路径。");
                CheckAttributes(node);
                if (node.Name == Svg + "path") CheckPath((string?)node.Attribute("d") ?? "");
            }
            return root;
        }
        catch (Exception error) when (error is XmlException or FormatException)
        {
            throw new InvalidDataException("SVG 编码或 XML 格式无效。", error);
        }
    }

    /// <summary>只接收路径样式、几何和必要的 SVG 元数据，将内联样式收敛到三个纯展示属性。</summary>
    /// <param name="node">当前根、分组或路径。会原地消除 style，避免向浏览器转发 CSS。</param>
    private static void CheckAttributes(XElement node)
    {
        if (node.Attribute("style") is { } style)
        {
            foreach (string declaration in style.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = declaration.Split(':', StringSplitOptions.TrimEntries);
                if (parts.Length != 2 || parts[0] is not ("fill" or "stroke" or "stroke-width"))
                    throw new InvalidDataException("不支持此 SVG 样式。");
                node.SetAttributeValue(parts[0], parts[1]);
            }
            style.Remove();
        }
        foreach (var attribute in node.Attributes())
        {
            if (attribute.IsNamespaceDeclaration || attribute.Name == XNamespace.Xml + "space") continue;
            string value = attribute.Value;
            switch (attribute.Name.ToString())
            {
                case "id": break;
                case "xml" when value == XNamespace.Xml.NamespaceName: break;
                case "version" when value is "1.0" or "1.1" or "2.0": break;
                case "font-size" when Number(value) >= 0: break;
                case "x" or "y" when node.Parent is null && Number(value) == 0: break;
                case "width" or "height" when node.Parent is null && (value == "100%" || Number(value) > 0): break;
                case "overflow" when node.Parent is null && value == "hidden": break;
                case "viewBox" when node.Parent is null: break;
                case "preserveAspectRatio" when node.Parent is null && value is "xMaxYMax" or "xMidYMid" or "xMidYMid meet": break;
                case "d" when node.Name == Svg + "path": break;
                case "stroke" or "fill" when value == "none" ||
                    (value.Length == 7 && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit)): break;
                case "stroke-width" when Number(value) >= 0: break;
                case "transform" when value.StartsWith("matrix(", StringComparison.Ordinal) && value.EndsWith(')'):
                    if (node.Ancestors().Count(parent => parent.Attribute("transform") != null) >= 4)
                        throw new InvalidDataException("SVG 矩阵变换嵌套过深。");
                    Numbers(value[7..^1], 6);
                    break;
                default: throw new InvalidDataException("SVG 包含未支持的属性或引用。");
            }
        }
    }

    /// <summary>检查路径命令和数值，避免向本机解析器和浏览器传递无限坐标或不完整的控制点。</summary>
    /// <param name="path">SVG d 属性，支持移动、直线、水平线、垂直线和贝塞尔曲线。</param>
    private static void CheckPath(string path)
    {
        ReadOnlySpan<char> data = path.AsSpan().Trim();
        if (data.Length is 0 or > 65536 || data[0] is not ('M' or 'm')) throw new InvalidDataException("SVG 路径缺少起点或超限。");
        int size = 0, count = 0;
        while (!data.IsEmpty)
        {
            if (char.IsWhiteSpace(data[0]) || data[0] == ',') { data = data[1..]; continue; }
            if (char.IsAsciiLetter(data[0]))
            {
                if (size > 0 && (count == 0 || count % size != 0)) throw new InvalidDataException("SVG 路径参数不足。");
                size = char.ToUpperInvariant(data[0]) switch
                {
                    'H' or 'V' => 1, 'M' or 'L' or 'T' => 2, 'S' or 'Q' => 4, 'C' => 6, 'Z' => 0,
                    _ => throw new InvalidDataException("不支持此 SVG 路径命令。"),
                };
                count = 0;
                data = data[1..];
                continue;
            }
            if (size == 0) throw new InvalidDataException("SVG 路径缺少命令。");
            int length = 1;
            while (length < data.Length && (char.IsAsciiDigit(data[length]) || data[length] == '.')) length++;
            Number(data[..length]);
            count++;
            data = data[length..];
        }
        if (size > 0 && (count == 0 || count % size != 0)) throw new InvalidDataException("SVG 路径参数不足。");
    }

    /// <summary>读取固定长度的坐标列表，支持逗号和空格两种间隔。</summary>
    /// <param name="text">视口或变换的参数串。</param>
    /// <param name="length">应有的数值数量。</param>
    /// <returns>不依赖运行区域的有限数值。</returns>
    private static float[] Numbers(string text, int length)
    {
        string[] values = text.Split([',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != length) throw new InvalidDataException("SVG 视口或变换参数数量错误。");
        return Array.ConvertAll(values, value => Number(value));
    }

    /// <summary>限制坐标范围，拒绝非数、无穷大和依赖区域的数字。</summary>
    /// <param name="value">一个坐标或长度。</param>
    /// <returns>经过边界检查的单精度值。</returns>
    private static float Number(ReadOnlySpan<char> value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) &&
        float.IsFinite(number) && Math.Abs(number) <= 100_000 ? number : throw new InvalidDataException("SVG 数值无效或过大。");

    /// <summary>将静态路径绘制到透明背景。长边限制为 1600 像素，防止模板声明任意大的画布。</summary>
    /// <param name="root">已验证的图形树。</param>
    /// <returns>可复用现有图片旋转、灰度和缩放逻辑的 PNG 地址。</returns>
    private static string Rasterize(XElement root)
    {
        NativeGraphicsRuntime.EnsureWindowsLibraries();
        float[] view = Numbers(root.Attribute("viewBox")!.Value, 4);
        float side = Math.Max(view[2], view[3]);
        float scale = Math.Clamp(side, 256, 1600) / side;
        using var bitmap = new SKBitmap((int)Math.Ceiling(view[2] * scale), (int)Math.Ceiling(view[3] * scale));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(scale);
        canvas.Translate(-view[0], -view[1]);
        Draw(canvas, root, SKColors.Black, null, 1);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
    }

    /// <summary>按文档顺序绘制分组，颜色与线宽沿父链继承，变换仅作用于当前子树。</summary>
    /// <param name="canvas">当前静态图画布。</param>
    /// <param name="node">当前图元。</param>
    /// <param name="fill">继承填充色，空表示不填充。</param>
    /// <param name="stroke">继承线色，空表示不描边。</param>
    /// <param name="width">继承线宽，零表示不描边。</param>
    private static void Draw(SKCanvas canvas, XElement node, SKColor? fill, SKColor? stroke, float width)
    {
        using var restore = new SKAutoCanvasRestore(canvas);
        if (node.Attribute("transform") is { } transform)
        {
            float[] m = Numbers(transform.Value[7..^1], 6);
            var matrix = new SKMatrix(m[0], m[2], m[4], m[1], m[3], m[5], 0, 0, 1);
            canvas.Concat(ref matrix);
        }
        if (node.Attribute("fill") is { } color) fill = color.Value == "none" ? null : SKColor.Parse(color.Value);
        if (node.Attribute("stroke") is { } outline) stroke = outline.Value == "none" ? null : SKColor.Parse(outline.Value);
        if (node.Attribute("stroke-width") is { } lineWidth) width = Number(lineWidth.Value);
        if (node.Attribute("d") is { } data)
        {
            using var path = SKPath.ParseSvgPathData(data.Value) ?? throw new InvalidDataException("SVG 路径无效。");
            using var paint = new SKPaint { IsAntialias = true };
            if (fill is { } background) { paint.Color = background; canvas.DrawPath(path, paint); }
            if (stroke is { } foreground && width > 0)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.Color = foreground;
                paint.StrokeWidth = width;
                canvas.DrawPath(path, paint);
            }
        }
        foreach (var child in node.Elements()) Draw(canvas, child, fill, stroke, width);
    }
}

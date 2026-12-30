using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>仅在行列各一层的动态标题格中接受固定几何的字段图片。静态角区、数值区和多层小计不具有相同的记录上下文。</summary>
    /// <param name="child">原型单元格的子节点。</param>
    /// <param name="prototypes">实际原型行，用于核实图片出现的位置。</param>
    /// <param name="appearance">已识别的动态外观。</param>
    /// <returns>布局可以按当前组的首条记录取图时返回真。</returns>
    private static bool IsSupportedMatrixPicture(XElement child, XElement[] prototypes, MatrixAppearanceTemplate appearance)
    {
        if (child.Name != "PictureObject" || child.HasElements || !IsMatrixFieldPicture(child) ||
            appearance.Headers.Count != 1 || appearance.Detail.RowHeaders.Count != 1 ||
            child.Attributes().Any(a => a.Name.LocalName is not ("Name" or "DataColumn" or "Left" or "Top" or "Width" or "Height" or "SizeMode" or "ImageAlign")))
            return false;
        return child.Parent == prototypes[0].Elements("TableCell").ElementAt(1)
            || child.Parent == prototypes[1].Elements("TableCell").First();
    }

    /// <summary>单元格图片不接收外部路径、网络资源、图片表达式或内嵌脚本。</summary>
    /// <param name="item">原生图片或产品保存的图片节点。</param>
    /// <returns>存在唯一字段绑定且没有其他来源时返回真。</returns>
    private static bool IsMatrixFieldPicture(XElement item) =>
        !string.IsNullOrWhiteSpace(GetString(item, "DataColumn")) &&
        string.IsNullOrWhiteSpace(GetString(item, "ImageSourceExpression")) &&
        string.IsNullOrWhiteSpace(GetString(item, "ImageLocation")) && item.Attribute("Image") is null &&
        !item.Attributes().Any(a => a.Name.LocalName.EndsWith("Event", StringComparison.Ordinal));

    /// <summary>保存分组标题原型的字段图片。字段名保留完整数据源路径，允许跨多个关系读取父表图片。</summary>
    /// <param name="source">表头物理原型。</param>
    /// <param name="target">布局和再保存共同使用的角色模板。</param>
    private static void ReadHeaderPictures(XElement source, TableCell target)
    {
        foreach (var item in source.Elements("PictureObject").Where(IsMatrixFieldPicture))
        {
            var picture = MapPicture(item);
            picture.Source = GetString(item, "DataColumn")!.Trim().Trim('[', ']');
            target.Components.Add(picture);
        }
    }
}

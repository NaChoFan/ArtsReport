using System.Xml;
using System.Xml.Linq;

namespace ArtsReport.Serialization;

/// <summary>静态XML表的公共词法规则，只处理XML原生标量和类型标记，不反射模型成员。</summary>
internal static class XmlCodecPrimitives
{
    internal static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    internal static XElement Nil(string name) => new(name, new XAttribute(Xsi + "nil", "true"));
    internal static XElement StringElement(string name, string value) => value.Length == 0 ? new XElement(name) : new XElement(name, value);
    internal static bool IsNil(XElement element) => element.Attribute(Xsi + "nil") is { } nil && XmlConvert.ToBoolean(nil.Value.Trim());
    internal static string TypeName(XElement element)
    {
        string name = element.Attribute(Xsi + "type")?.Value.Trim() ?? string.Empty;
        int colon = name.IndexOf(':');
        if (colon >= 0)
        {
            string prefix = name[..colon];
            if (element.GetNamespaceOfPrefix(prefix)?.NamespaceName != string.Empty)
                throw new InvalidOperationException("XML模型类型的命名空间无效。");
            name = name[(colon + 1)..];
        }
        if (name.Length > 0) XmlConvert.VerifyNCName(name);
        return name;
    }
    internal static InvalidOperationException PropertyError(XElement element, string property, Exception error)
    {
        IXmlLineInfo line = element;
        return new InvalidOperationException($"XML属性{property}（行{line.LineNumber}，列{line.LinePosition}）无效：{error.Message}", error);
    }
    internal static string Format(bool value) => XmlConvert.ToString(value);
    internal static string Format(int value) => XmlConvert.ToString(value);
    internal static string Format(long value) => XmlConvert.ToString(value);
    internal static string Format(double value) => XmlConvert.ToString(value);
    internal static string Format(float value) => XmlConvert.ToString(value);
    internal static string Format(decimal value) => XmlConvert.ToString(value);
    internal static string Format(short value) => XmlConvert.ToString(value);
    internal static string Format(ushort value) => XmlConvert.ToString(value);
    internal static string Format(uint value) => XmlConvert.ToString(value);
    internal static string Format(ulong value) => XmlConvert.ToString(value);
    internal static string Format(byte value) => XmlConvert.ToString(value);
    internal static string Format(sbyte value) => XmlConvert.ToString(value);
    internal static string Format(char value) => XmlConvert.ToString((ushort)value);
    internal static string Format(DateTime value) => XmlConvert.ToString(value, XmlDateTimeSerializationMode.RoundtripKind);
    internal static string Format(TimeSpan value) => XmlConvert.ToString(value);
    internal static string Format(Guid value) => XmlConvert.ToString(value);
    internal static bool ReadBoolean(string value) => XmlConvert.ToBoolean(value.Trim());
    internal static int ReadInt32(string value) => XmlConvert.ToInt32(value);
    internal static long ReadInt64(string value) => XmlConvert.ToInt64(value);
    internal static double ReadDouble(string value) => XmlConvert.ToDouble(value);
    internal static float ReadSingle(string value) => XmlConvert.ToSingle(value);
    internal static decimal ReadDecimal(string value) => XmlConvert.ToDecimal(value);
    internal static short ReadInt16(string value) => XmlConvert.ToInt16(value);
    internal static ushort ReadUInt16(string value) => XmlConvert.ToUInt16(value);
    internal static uint ReadUInt32(string value) => XmlConvert.ToUInt32(value);
    internal static ulong ReadUInt64(string value) => XmlConvert.ToUInt64(value);
    internal static byte ReadByte(string value) => XmlConvert.ToByte(value);
    internal static sbyte ReadSByte(string value) => XmlConvert.ToSByte(value);
    internal static char ReadChar(string value) => (char)XmlConvert.ToUInt16(value);
    internal static DateTime ReadDateTime(string value) => XmlConvert.ToDateTime(value, XmlDateTimeSerializationMode.RoundtripKind);
    internal static TimeSpan ReadTimeSpan(string value) => XmlConvert.ToTimeSpan(value);
    internal static Guid ReadGuid(string value) => XmlConvert.ToGuid(value);
}

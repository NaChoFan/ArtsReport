using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace ArtsReport.Layout.Maps;

/// <summary>从宿主明确提供的二维 SHP 和可选 DBF 生成内嵌 GeoJSON。不访问模板路径，也不做未知坐标系猜测。</summary>
public static class ShapefileImporter
{
    /// <summary>读入经纬度坐标的点、多点、折线及多边形，按记录序号关联属性。删除标记的记录不参与显示。</summary>
    /// <param name="shp">WGS84 的完整 .shp 文件内容，最大 8 MiB。</param>
    /// <param name="dbf">可选的 dBASE 属性数据，最大 8 MiB。提供时记录数必须与 SHP 一致。</param>
    /// <param name="encoding">DBF 文本编码，默认使用严格 UTF-8。旧数据由调用方提供实际代码页。</param>
    /// <param name="cancellationToken">每条记录及每组坐标前检查取消。</param>
    /// <returns>可直接赋给地图对象的 GeoJSON 特征集合。</returns>
    /// <exception cref="InvalidDataException">文件不符合支持的格式、坐标范围或大小限制。</exception>
    public static string ToGeoJson(ReadOnlyMemory<byte> shp, ReadOnlyMemory<byte> dbf = default,
        Encoding? encoding = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = shp.Span;
        if (bytes.Length is < 100 or > 8388608 || dbf.Length > 8388608 || BinaryPrimitives.ReadInt32BigEndian(bytes) != 9994 ||
            BinaryPrimitives.ReadInt32BigEndian(bytes[24..]) * 2L != bytes.Length || Int(bytes, 28) != 1000)
            throw new InvalidDataException("SHP 文件头无效，或 SHP、DBF 单个文件超过 8 MiB。");
        int kind = Int(bytes, 32);
        if (kind is not (1 or 3 or 5 or 8)) throw new InvalidDataException("只支持二维点、多点、折线和多边形 SHP。");
        var attributes = dbf.IsEmpty ? null : new MapAttributeTable(dbf, encoding ?? new UTF8Encoding(false, true));
        using MemoryStream stream = new();
        using var json = new Utf8JsonWriter(stream);
        json.WriteStartObject();
        json.WriteString("type", "FeatureCollection");
        json.WriteStartArray("features");
        int record = 0, totalPoints = 0;
        for (int offset = 100; offset < bytes.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++record > 5000 || bytes.Length - offset < 12 || BinaryPrimitives.ReadInt32BigEndian(bytes[offset..]) != record)
                throw new InvalidDataException("SHP 记录编号或长度无效，记录数不得超过 5000。");
            long count = BinaryPrimitives.ReadInt32BigEndian(bytes[(offset + 4)..]) * 2L;
            offset += 8;
            if (count < 4 || count > bytes.Length - offset) throw new InvalidDataException("SHP 记录被截断。");
            var block = bytes.Slice(offset, (int)count);
            offset += (int)count;
            int type = Int(block, 0);
            if (type == 0 ? count != 4 : type != kind) throw new InvalidDataException("SHP 空记录长度或记录类型与文件头不一致。");
            if (attributes?.Deleted(record - 1) == true || type == 0) continue;
            json.WriteStartObject();
            json.WriteString("type", "Feature");
            json.WriteNumber("id", record);
            json.WriteStartObject("properties");
            attributes?.Write(record - 1, json);
            json.WriteEndObject();
            json.WriteStartObject("geometry");
            WriteGeometry(json, block, type, ref totalPoints, cancellationToken);
            json.WriteEndObject();
            json.WriteEndObject();
            if (json.BytesCommitted + json.BytesPending > 8388500) throw new InvalidDataException("转换结果超过 8 MiB。");
        }
        if (attributes is not null && attributes.Count != record) throw new InvalidDataException("SHP 与 DBF 记录数不同。");
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>先以长整数检查整个坐标区的边界，再读取点和分段。多边形外环为顺时针，内环跟随所属外环。</summary>
    private static void WriteGeometry(Utf8JsonWriter writer, ReadOnlySpan<byte> block, int kind, ref int total, CancellationToken token)
    {
        int parts = kind is 1 or 8 ? 1 : Int(block, 36);
        int count = kind == 1 ? 1 : Int(block, kind == 8 ? 36 : 40);
        if (parts is < 1 or > 5000 || count < parts || count > 120000 - total)
            throw new InvalidDataException("SHP 分段数量无效或顶点数超过 12 万。");
        int data = kind == 1 ? 4 : kind == 8 ? 40 : 44 + parts * 4;
        if (data + count * 16 != block.Length) throw new InvalidDataException("SHP 点数组长度不正确。");
        total += count;
        writer.WriteString("type", kind switch { 1 => "Point", 8 => "MultiPoint", 3 => "MultiLineString", _ => "MultiPolygon" });
        writer.WritePropertyName("coordinates");
        if (kind == 1) { WritePoint(writer, block[data..]); return; }
        writer.WriteStartArray();
        for (int p = 0; p < parts; p++)
        {
            token.ThrowIfCancellationRequested();
            int start = kind == 8 ? 0 : Int(block, 44 + p * 4);
            int end = p + 1 == parts ? count : Int(block, 48 + p * 4);
            if (start < 0 || start >= end || end > count || p == 0 && start != 0 ||
                kind != 8 && (end - start < (kind == 5 ? 4 : 2) || end - start > 4096))
                throw new InvalidDataException("SHP 路径索引、长度或顶点数无效。");
            if (kind == 5)
            {
                double twiceArea = 0;
                for (int i = start; i < end - 1; i++)
                {
                    var pair = block[(data + 16 * i)..];
                    twiceArea += Coordinate(pair) * Coordinate(pair[24..]) - Coordinate(pair[8..]) * Coordinate(pair[16..]);
                }
                if (twiceArea == 0 || p == 0 && twiceArea > 0 ||
                    !block.Slice(data + 16 * start, 16).SequenceEqual(block.Slice(data + 16 * (end - 1), 16)))
                    throw new InvalidDataException("SHP 多边形需要闭合、非零面积及顺时针外环。");
                if (twiceArea < 0)
                {
                    if (p > 0) writer.WriteEndArray();
                    writer.WriteStartArray();
                }
            }
            if (kind != 8) writer.WriteStartArray();
            // GeoJSON 和 ESRI 面外环的绕行方向相反。
            for (int i = start; i < end; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                int index = kind == 5 ? end - 1 - (i - start) : i;
                WritePoint(writer, block[(data + 16 * index)..]);
            }
            if (kind != 8) writer.WriteEndArray();
        }
        if (kind == 5) writer.WriteEndArray();
        writer.WriteEndArray();
    }

    /// <summary>写经纬度坐标，超出 WGS84 角度范围的投影坐标要求先由 GIS 软件转换。</summary>
    private static void WritePoint(Utf8JsonWriter writer, ReadOnlySpan<byte> point)
    {
        double x = Coordinate(point), y = Coordinate(point[8..]);
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 180 || Math.Abs(y) > 90)
            throw new InvalidDataException("SHP 坐标无效，请先转为 WGS84 经度、纬度。");
        writer.WriteStartArray();
        writer.WriteNumberValue(x);
        writer.WriteNumberValue(y);
        writer.WriteEndArray();
    }

    /// <summary>记录体采用小端 IEEE 754 双精度。</summary>
    private static double Coordinate(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadDoubleLittleEndian(bytes);

    /// <summary>读取文件头或记录内的小端整数字段，拒绝不完整的记录。</summary>
    private static int Int(ReadOnlySpan<byte> bytes, int offset) => bytes.Length - offset >= 4
        ? BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]) : throw new InvalidDataException("SHP 数量字段被截断。");
}

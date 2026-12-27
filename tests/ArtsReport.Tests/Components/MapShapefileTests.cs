using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Layout.Maps;

namespace ArtsReport.Tests.Components;

/// <summary>用独立构造的二进制记录校验 SHP 大小端、分段索引及 DBF 行关联。</summary>
public sealed class MapShapefileTests
{
    /// <summary>被删除的属性记录仍占一行，下一条记录保留自己的坐标、编号、前导零与中文。</summary>
    [Fact]
    public void DeletedDbfRecordsDoNotShiftCoordinates()
    {
        byte[] dbf = new byte[89];
        dbf[0] = 3;
        dbf[4] = 2;
        dbf[8] = 65;
        dbf[10] = 12;
        "NAME"u8.CopyTo(dbf.AsSpan(32));
        dbf[43] = (byte)'C';
        dbf[48] = 11;
        dbf[64] = 13;
        dbf[65] = (byte)'*';
        dbf[77] = (byte)' ';
        Encoding.UTF8.GetBytes("001南区").CopyTo(dbf, 78);
        byte[] shp = Build(1, [(117, 29), (123, 41)]);
        string json = ShapefileImporter.ToGeoJson(shp, dbf);
        using var parsed = JsonDocument.Parse(json);
        var feature = Assert.Single(parsed.RootElement.GetProperty("features").EnumerateArray());
        Assert.Equal(2, feature.GetProperty("id").GetInt32());
        Assert.Equal("001南区", feature.GetProperty("properties").GetProperty("NAME").GetString());
        Assert.Equal(123, feature.GetProperty("geometry").GetProperty("coordinates")[0].GetDouble());
        var box = MapGeometry.Create(new MapObject { GeoJson = json, Width = 80, Height = 50 });
        Assert.Equal("001南区", Assert.Single(box.Components.OfType<TextObject>()).Text);
        dbf[4] = 1;
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(shp, dbf));
    }

    /// <summary>二维点集、折线和带孔区域完成 SHP 到 GeoJSON 再到图形组件的转换。</summary>
    /// <param name="type">SHP 对象编号。</param>
    /// <param name="kind">布局图形类别。</param>
    /// <param name="count">输出图形总数。</param>
    [Theory]
    [InlineData(8, ShapeKind.Ellipse, 10)]
    [InlineData(3, ShapeKind.Polyline, 2)]
    [InlineData(5, ShapeKind.Polygon, 1)]
    public void MultipartRecordsKeepSegmentsAndHoles(int type, ShapeKind kind, int count)
    {
        byte[] shp = Build(type, [(0,0), (0,8), (8,8), (8,0), (0,0), (1,1), (3,1), (3,3), (1,3), (1,1)]);
        var map = new MapObject { GeoJson = ShapefileImporter.ToGeoJson(shp), Width = 100, Height = 70, ShowLabels = false };
        var shapes = MapGeometry.Create(map).Components.OfType<ShapeObject>().ToArray();
        Assert.Equal(count, shapes.Length);
        Assert.All(shapes, x => Assert.Equal(kind, x.Kind));
        if (kind == ShapeKind.Polygon) Assert.Equal(11, shapes[0].Points.Count);
        if (kind == ShapeKind.Polyline) Assert.All(shapes, x => Assert.Equal(5, x.Points.Count));
    }

    /// <summary>长度伪造、坐标系不符、截断、取消及错误的分段不能返回部分有效地图。</summary>
    [Fact]
    public void MalformedDataFailsBeforeReturningAnyShapes()
    {
        byte[] shp = Build(1, [(112, 44)]);
        Assert.Throws<OperationCanceledException>(() => ShapefileImporter.ToGeoJson(shp, cancellationToken: new CancellationToken(true)));
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(shp.AsMemory(0, 120)));
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(shp, new byte[6]));
        BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(104), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(shp));
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(Build(1, [(111000, 202003)])));
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(Build(1, [(double.NaN, 12)])));
        Assert.Throws<InvalidDataException>(() => ShapefileImporter.ToGeoJson(Build(3, [(1,1),(2,2)])));
    }

    /// <summary>按公开格式构造点记录或含两段的面线记录。文件偏移和正文长度以 16 位字为单位。</summary>
    private static byte[] Build(int type, (double X, double Y)[] points)
    {
        int prefix = type == 1 ? 4 : type == 8 ? 40 : 52;
        int records = type == 1 ? points.Length : 1;
        int size = prefix + 16 * points.Length / records;
        byte[] bytes = new byte[100 + records * (8 + size)];
        BinaryPrimitives.WriteInt32BigEndian(bytes, 9994);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(24), bytes.Length / 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), 1000);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32), type);
        for (int r = 0; r < records; r++)
        {
            var record = bytes.AsSpan(100 + r * (size + 8));
            BinaryPrimitives.WriteInt32BigEndian(record, r + 1);
            BinaryPrimitives.WriteInt32BigEndian(record[4..], size / 2);
            var block = record[8..];
            BinaryPrimitives.WriteInt32LittleEndian(block, type);
            if (type == 8) BinaryPrimitives.WriteInt32LittleEndian(block[36..], points.Length);
            if (type is 3 or 5)
            {
                BinaryPrimitives.WriteInt32LittleEndian(block[36..], 2);
                BinaryPrimitives.WriteInt32LittleEndian(block[40..], points.Length);
                BinaryPrimitives.WriteInt32LittleEndian(block[48..], 5);
            }
            for (int i = 0; i < points.Length / records; i++)
            {
                var point = points[r + i];
                BinaryPrimitives.WriteDoubleLittleEndian(block[(prefix + 16 * i)..], point.X);
                BinaryPrimitives.WriteDoubleLittleEndian(block[(prefix + 16 * i + 8)..], point.Y);
            }
        }
        return bytes;
    }
}

using Demo.Warehouse.Models;
using Microsoft.Data.Sqlite;

namespace Demo.Warehouse.Data;

/// <summary>首日演示所用的办公用品档案和五笔业务，商品初始量为零，库存全部由单据产生。</summary>
internal static class WarehouseSeed
{
    private static readonly Product[] Catalog =
    [
        new("BG-1001", "多功能复印纸", "A4 80g", "箱", 0, 119.50m),
        new("BG-1002", "高速打印纸", "A3 70g", "箱", 0, 168.00m),
        new("BG-1003", "蓝色中性笔", "0.5mm 12支", "盒", 0, 19.80m),
        new("BG-1004", "黑色中性笔", "0.5mm 12支", "盒", 0, 19.80m),
        new("BG-1005", "双头记号笔", "黑色 10支", "盒", 0, 24.60m),
        new("BG-1006", "荧光标记笔", "6色套装", "套", 0, 12.50m),
        new("BG-1007", "自动铅笔", "0.7mm", "支", 0, 3.80m),
        new("BG-1008", "办公橡皮", "小号 30块", "盒", 0, 22.50m),
        new("BG-1009", "线圈笔记本", "A5 80页", "本", 0, 6.90m),
        new("BG-1010", "硬面抄", "B5 100页", "本", 0, 8.40m),
        new("BG-1011", "彩色便签纸", "76mm 5本", "包", 0, 9.60m),
        new("BG-1012", "商务记事本", "A5 120页", "本", 0, 16.00m),
        new("BG-1013", "档案盒", "A4 55mm", "个", 0, 7.50m),
        new("BG-1014", "透明文件袋", "A4 20只", "包", 0, 13.20m),
        new("BG-1015", "双强力文件夹", "A4 蓝色", "个", 0, 6.00m),
        new("BG-1016", "拉杆报告夹", "A4 10只", "包", 0, 12.00m),
        new("BG-1017", "牛皮纸档案袋", "A4 50只", "包", 0, 21.50m),
        new("BG-1018", "横式文件盘", "三层", "套", 0, 29.00m),
        new("BG-1019", "长尾票夹", "25mm 48只", "盒", 0, 11.80m),
        new("BG-1020", "回形针", "100枚", "盒", 0, 1.75m),
        new("BG-1021", "省力订书机", "12号", "台", 0, 22.80m),
        new("BG-1022", "订书钉", "12号 1000枚", "盒", 0, 1.30m),
        new("BG-1023", "打孔器", "双孔 20页", "台", 0, 19.90m),
        new("BG-1024", "起钉器", "标准型", "个", 0, 3.70m),
        new("BG-1025", "固体胶", "21g", "支", 0, 2.25m),
        new("BG-1026", "液体胶水", "125ml", "瓶", 0, 2.80m),
        new("BG-1027", "办公剪刀", "170mm", "把", 0, 7.90m),
        new("BG-1028", "金属美工刀", "18mm", "把", 0, 6.50m),
        new("BG-1029", "桌面计算器", "12位", "台", 0, 38.00m),
        new("BG-1030", "橡胶鼠标垫", "260×210mm", "张", 0, 7.20m),
        new("BG-1031", "无线鼠标", "2.4GHz", "个", 0, 45.90m),
        new("BG-1032", "有线键盘", "USB 104键", "个", 0, 55.00m),
        new("BG-1033", "高速优盘", "64GB", "个", 0, 36.50m),
        new("BG-1034", "桌面插排", "6位 3m", "个", 0, 42.00m),
        new("BG-1035", "黑色硒鼓", "标准容量", "支", 0, 158.00m),
        new("BG-1036", "黑色墨盒", "高容量", "个", 0, 92.50m),
        new("BG-1037", "彩色墨盒", "三色", "个", 0, 129.00m),
        new("BG-1038", "标签色带", "12mm 黑字", "盒", 0, 32.80m),
        new("BG-1039", "热敏标签纸", "60×40mm", "卷", 0, 11.20m),
        new("BG-1040", "收银纸", "80×60mm", "卷", 0, 3.60m),
        new("BG-1041", "透明封箱胶带", "48mm 100m", "卷", 0, 8.85m),
        new("BG-1042", "双面胶带", "12mm 10m", "卷", 0, 2.60m),
        new("BG-1043", "牛皮纸胶带", "50mm 30m", "卷", 0, 6.20m),
        new("BG-1044", "封箱器", "50mm", "把", 0, 14.00m),
        new("BG-1045", "快递打包箱", "五层 3号", "只", 0, 4.30m),
        new("BG-1046", "防震气泡膜", "50cm 30m", "卷", 0, 19.50m),
        new("BG-1047", "仓储周转筐", "32L", "个", 0, 29.80m),
        new("BG-1048", "塑封膜", "A4 100张", "包", 0, 34.90m)
    ];

    /// <summary>只在新建演示库时写入商品目录，提交权留给创建仓库的外层事务。</summary>
    /// <param name="transaction">含建表操作的写事务。</param>
    internal static void InsertProducts(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Products (Sku, Name, Spec, Unit, UnitPriceCents)
            VALUES ($sku, $name, $spec, $unit, $price)
            """;
        foreach (Product product in Catalog)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$sku", product.Sku);
            command.Parameters.AddWithValue("$name", product.Name);
            command.Parameters.AddWithValue("$spec", product.Spec);
            command.Parameters.AddWithValue("$unit", product.Unit);
            command.Parameters.AddWithValue("$price", (long)(product.UnitPrice * 100m));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>按时间顺序生成开仓采购、销售发货和后续补货，首张入库单用于检验跨页打印。</summary>
    /// <param name="today">新建库当天的本地日期，后续启动不会重算历史日期。</param>
    /// <returns>五张待过账单据，较新的两张短单便于直接核对金额和打印明细。</returns>
    internal static IEnumerable<StockPosting> CreateDocuments(DateOnly today)
    {
        yield return new StockPosting(true, "远帆办公用品有限公司", "沈岚", today.AddDays(-6), "首批备货，按货位分类上架。",
            Catalog.Select((item, index) => new StockEntry(item.Sku, 20 + (index % 8) * 5, item.UnitPrice)).ToArray());
        yield return new StockPosting(false, "青禾文具店", "何嘉", today.AddDays(-4), "门店自提，已核对数量。",
            [new("BG-1003", 5, 26.50m), new("BG-1011", 8, 13.50m), new("BG-1027", 4, 10.00m)]);
        yield return new StockPosting(true, "恒川包装材料有限公司", "陆宁", today.AddDays(-2), "耗材补货，整箱验收。",
            [new("BG-1041", 60, 8.30m), new("BG-1043", 50, 6.00m), new("BG-1045", 120, 4.20m), new("BG-1046", 20, 18.50m)]);
        yield return new StockPosting(false, "星桥设计工作室", "周妍", today.AddDays(-1), "按客户订单配货，随货附清单。",
            [new("BG-1001", 4, 139.00m), new("BG-1004", 6, 26.00m), new("BG-1009", 15, 9.90m),
             new("BG-1013", 12, 9.60m), new("BG-1035", 2, 198.00m)]);
        yield return new StockPosting(true, "启辰文具供应有限公司", "沈岚", today, "常用办公物资补货，验收合格。",
            [new("BG-1001", 20, 119.50m), new("BG-1004", 36, 19.80m), new("BG-1009", 60, 6.90m),
             new("BG-1013", 30, 7.50m), new("BG-1021", 12, 22.80m), new("BG-1039", 50, 11.20m)]);
    }
}

using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration.ScriptHosting;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>通过实际的源生成协议验证独立脚本宿主的参数、行、汇总和关系绑定。</summary>
public sealed class ScriptHostSnapshotTests
{
    /// <summary>强类型标量应保留精度、时区和空值语义，包括普通 JSON 数字无法准确表示的值。</summary>
    [Fact]
    public void ScalarsKeepClrTypeAndValue()
    {
        object?[] values =
        [
            null, DBNull.Value, false, '字', "参数", (sbyte)-1, byte.MaxValue, short.MinValue, ushort.MaxValue,
            int.MinValue, uint.MaxValue, long.MinValue, ulong.MaxValue, float.MaxValue, double.NaN, decimal.MaxValue,
            Guid.NewGuid(), new DateTime(638703142412345678, DateTimeKind.Utc),
            new DateTimeOffset(638703142412345678, TimeSpan.FromHours(5.5)), new DateOnly(2026, 12, 27),
            new TimeOnly(123456789), TimeSpan.FromTicks(-123456789)
        ];
        ReportExecutionContext source = new();
        source.Parameters.Set("Values", values);
        var copy = RoundTrip(source, true).Restore(null, new ReportDocument());
        var actual = Assert.IsType<object?[]>(copy.Parameters.Get("values"));
        Assert.Equal(values.Length, actual.Length);
        for (int i = 0; i < values.Length; i++)
        {
            Assert.Equal(values[i]?.GetType(), actual[i]?.GetType());
            Assert.Equal(values[i], actual[i]);
        }
        Assert.Equal(DateTimeKind.Utc, Assert.Single(actual.OfType<DateTime>()).Kind);
        Assert.Equal(TimeSpan.FromHours(5.5), Assert.Single(actual.OfType<DateTimeOffset>()).Offset);
    }

    /// <summary>不修改字典或数组时不能误报参数回写；原位修改元素后必须识别其变化。</summary>
    [Fact]
    public void NestedValuesAreComparedByContent()
    {
        ReportExecutionContext source = new();
        source.Parameters.Set("Settings", new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bytes"] = new byte[] { 0, 127, 255 }, ["Names"] = new string?[] { null, "明细" },
            ["Amounts"] = new decimal[] { 12.34567890123456789012m }, ["Empty"] = Array.Empty<int>()
        });
        ScriptValue before = ScriptValue.From(source.Parameters.Get("Settings"));
        var restored = Assert.IsType<Dictionary<string, object?>>(RoundTrip(source, true).Parameters["Settings"].ToObject());
        Assert.Equal(new byte[] { 0, 127, 255 }, Assert.IsType<byte[]>(restored["bytes"]));
        Assert.Equal(new string?[] { null, "明细" }, Assert.IsType<string?[]>(restored["names"]));
        Assert.Empty(Assert.IsType<int[]>(restored["empty"]));
        Assert.True(before.SameValue(ScriptValue.From(restored)));
        Assert.IsType<decimal[]>(restored["Amounts"])[0] += 1m;
        Assert.False(before.SameValue(ScriptValue.From(restored)));
        Assert.False(ScriptValue.From(1).SameValue(ScriptValue.From(1L)));
        Assert.False(ScriptValue.From(null).SameValue(ScriptValue.From(DBNull.Value)));
    }

    /// <summary>协议只处理已登记的值，遇到业务实例、未登记类型标识或循环引用时安全失败。</summary>
    [Fact]
    public void UnsupportedValuesFailExplicitly()
    {
        object?[] cycle = new object?[1];
        cycle[0] = cycle;
        Assert.Throws<ReportScriptException>(() => ScriptValue.From(cycle));
        Assert.Throws<ReportScriptException>(() => ScriptValue.From(new ReportDocument()));
        Assert.Throws<ReportScriptException>(() => new ScriptValue { Kind = "System.Type" }.ToObject());
    }

    /// <summary>首次传入数据表后，逐行求值应复用关系索引和输出参数，并清除上一组的临时状态。</summary>
    [Fact]
    public void RowUpdatesRetainTablesAndClearExpiredScopes()
    {
        ReportDocument document = new();
        document.DataRelations.Add(new()
        {
            Name = "Order", ParentDataSourceName = "Orders", ChildDataSourceName = "Items",
            ParentColumns = "Id", ChildColumns = "OrderId"
        });
        ReportDataTable orders = new("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 1, ["Name"] = "甲" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = "乙" })
        ]);
        orders.OutputParameters.Add("Count", 2);
        ReportDataRow row = new(new Dictionary<string, object?> { ["OrderId"] = 1 });
        ReportExecutionContext source = new()
        {
            CurrentRow = row, CurrentDataSourceName = "Items", ResolveRelatedFieldValue = (_, _, _) => throw new InvalidOperationException(),
            CurrentPageNumber = 2, AbsolutePageNumber = 5, TotalPages = 8, IsFirstPass = true, IsFinalPass = false,
            CurrentGroupRows = [row], FooterRows = new Dictionary<string, ReportDataRow> { ["Items"] = row },
            CurrentMatrixCell = new() { Name = "Cross", RowIndex = 3, ColumnIndex = 4, AggregateValue = 8.5 }
        };
        source.SetTable(orders);
        source.SetTotalValue("Sum", 12.345m);
        var context = RoundTrip(source, true).Restore(null, document);
        Assert.Equal("甲", context.GetCurrentFieldValue("Order.Name"));
        Assert.Equal(2, Assert.Single(context.Tables).OutputParameters["count"]);
        Assert.Equal(1, Assert.Single(context.CurrentGroupRows!).Get("OrderId"));
        Assert.Equal(1, context.FooterRows!["items"].Get("OrderId"));
        Assert.Equal(8.5, context.CurrentMatrixCell?.AggregateValue);
        Assert.Equal(12.345m, context.GetTotalValue("sum"));
        Assert.Equal((2, 5, 8, true, false), (context.CurrentPageNumber, context.AbsolutePageNumber, context.TotalPages, context.IsFirstPass, context.IsFinalPass));

        row.Set("OrderId", 2);
        source.ClearTotals();
        source.CurrentGroupRows = null;
        source.FooterRows = null;
        source.CurrentMatrixCell = null;
        var next = RoundTrip(source, false);
        Assert.Null(next.Tables);
        Assert.Same(context, next.Restore(context, document));
        Assert.Equal("乙", context.GetCurrentFieldValue("Order.Name"));
        Assert.Null(context.GetTotalValue("sum"));
        Assert.Null(context.CurrentGroupRows);
        Assert.Null(context.FooterRows);
        Assert.Null(context.CurrentMatrixCell);
        var idle = RoundTrip(new ReportExecutionContext(), true).Restore(context, document);
        Assert.Empty(idle.Tables);
        Assert.Null(idle.ResolveRelatedFieldValue);
        Assert.Null(idle.CurrentRow);
    }

    /// <summary>使用应用和脚本进程共同的 JSON 元数据进行一次完整往返。</summary>
    /// <param name="source">调用点的运行上下文。</param>
    /// <param name="includeTables">是否首次绑定数据表。</param>
    /// <returns>经过协议序列化和反序列化后的独立快照。</returns>
    private static ScriptContextSnapshot RoundTrip(ReportExecutionContext source, bool includeTables)
    {
        ScriptRequest request = new()
        {
            Version = ScriptProtocolJsonContext.Version, Operation = ScriptOperation.Evaluate,
            Code = "Page", Culture = "zh-CN", UICulture = "zh-CN", Context = ScriptContextSnapshot.Capture(source, includeTables)
        };
        var contract = ScriptProtocolJsonContext.Default.ScriptRequest;
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(request, contract);
        return JsonSerializer.Deserialize(payload, contract)!.Context;
    }
}

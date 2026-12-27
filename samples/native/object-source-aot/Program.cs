using System.Runtime.CompilerServices;
using ArtsReport.Core;
using ArtsReport.Data;
using ObjectSourceAot.Models;

if (RuntimeFeature.IsDynamicCodeSupported)
    throw new InvalidOperationException("本样本必须发布为Native AOT后运行，不能把普通dotnet run当作AOT验收。");

ReportDataSource definition = new() { Name = "Rows", Kind = ReportDataSourceKind.Object };
ReportDataResolveOptions options = new();
options.SetObjectSource("Rows", new[] { new Order("原生业务商品", 12.5m) }, item =>
    new Dictionary<string, object?> { ["Name"] = item.Name, ["Amount"] = item.Amount });
ReportDataTable table = await new ObjectDataSourceResolver().ResolveAsync(definition, options);
if (table.Rows.Count != 1 || !Equals(table.Rows[0].Get("Name"), "原生业务商品") || !Equals(table.Rows[0].Get("Amount"), 12.5m))
    throw new InvalidOperationException("AOT显式业务字段投影不正确。");

// 显式运行数据应替换模板SQL定义，而不是要求AOT宿主再创建业务数据库连接。
ReportDataSource sql = new() { Name = "Sales", Kind = ReportDataSourceKind.Sql, Query = "SELECT Name, Amount FROM Sales", Source = "must-not-be-read",
    Fields = [new() { Name = "Amount", DataType = "Decimal" }] };
ReportDocument report = new() { DataSources = [sql] };
int opened = 0;
ReportDataResolveOptions objectOverride = new() { CreateDbConnection = _ => { opened++; throw new InvalidOperationException("显式绑定不得连接数据库。"); } };
objectOverride.SetObjectSource("Sales", new[] { new Order("对象覆盖SQL", 12.5m) }, item => new Dictionary<string, object?> { ["Name"] = item.Name, ["Amount"] = item.Amount });
ReportExecutionContext objectContext = await new ReportDataService().ResolveAsync(report, objectOverride);
if (!Equals(objectContext.Tables.Single().Rows.Single().Get("Name"), "对象覆盖SQL")) throw new InvalidOperationException("AOT对象覆盖没有进入数据表。");
ReportDataResolveOptions jsonOverride = new() { CreateDbConnection = objectOverride.CreateDbConnection };
jsonOverride.InlineJsonSources["Sales"] = "[{\"Name\":\"JSON覆盖SQL\",\"Amount\":9007199254740993.25}]";
ReportExecutionContext jsonContext = await new ReportDataService().ResolveAsync(report, jsonOverride);
if (!Equals(jsonContext.Tables.Single().Rows.Single().Get("Amount"), 9007199254740993.25m)
    || opened != 0 || sql.Kind != ReportDataSourceKind.Sql || sql.Source != "must-not-be-read" || sql.Query != "SELECT Name, Amount FROM Sales")
    throw new InvalidOperationException("AOT JSON覆盖精度、数据库隔离或原模板保留不正确。");
Console.WriteLine("Native AOT JSON/object SQL overrides: passed; database connections: 0; template unchanged.");

// 模板显式路径只遍历字典/数据行，不为嵌套未知DTO偷偷开启反射。真实AOT运行与普通JIT测试分别留证。
ReportDataSource nested = new() { Name = "Nested", Fields = [new() { Name = "Money", Path = "Customer.Amount", DataType = "System.Decimal?" }, new() { Name = "Optional", Path = "Customer.Optional" }] };
ReportDataResolveOptions nestedOptions = new();
nestedOptions.ObjectSources["Nested"] = new[] { new Dictionary<string, object?> { ["Customer"] = new Dictionary<string, object?>
    { ["Amount"] = 12345678901234567890.12345678m, ["Optional"] = null } } };
ReportDataRow nestedRow = (await new ObjectDataSourceResolver().ResolveAsync(nested, nestedOptions)).Rows.Single();
if (!Equals(nestedRow.Get("Money"), 12345678901234567890.12345678m) || !Equals(nestedRow.Get("Customer.Amount"), nestedRow.Get("Money")) || nestedRow.Get("Optional") is not null)
    throw new InvalidOperationException("AOT字典嵌套路径或金额精度不正确。");
IDictionary<string, object?> expando = new System.Dynamic.ExpandoObject();
expando["Customer"] = new Dictionary<string, object?> { ["Amount"] = 17.25m };
nestedOptions.ObjectSources["Nested"] = new[] { expando };
if (!Equals((await new ObjectDataSourceResolver().ResolveAsync(nested, nestedOptions)).Rows.Single().Get("Money"), 17.25m))
    throw new InvalidOperationException("AOT泛型字段字典根行被误判为集合。");
nestedOptions.ObjectSources["Nested"] = new[] { new Dictionary<string, object?> { ["Customer"] = new Order("嵌套未知业务对象", 1m) } };
bool nestedRejected = false;
try { await new ObjectDataSourceResolver().ResolveAsync(nested, nestedOptions); }
catch (ReportDataSourceException exception) when (exception.Message.Contains("显式投影", StringComparison.Ordinal)) { nestedRejected = true; }
if (!nestedRejected) throw new InvalidOperationException("AOT嵌套未知业务对象反射未明确拒绝。");
Console.WriteLine("Native AOT explicit object paths: passed; exact decimal/null/generic dictionary root; nested unknown reflection: explicitly rejected; no device access.");

// 简单类型行是明确的内建Value契约，不依靠反射Length/Ticks等属性；未知业务结构体仍不能绕过AOT边界。
decimal?[] amounts = [null, 12345678901234567890.12345678m];
ReportDataSource scalar = new() { Name = "Scalar", Fields = ObjectDataSchema.DiscoverFields(amounts).ToList() };
if (scalar.Fields.Count != 1 || scalar.Fields[0].Name != "Value" || scalar.Fields[0].DataType != "System.Decimal?")
    throw new InvalidOperationException("AOT已知标量数组的Value架构不正确。");
ReportDataResolveOptions scalarOptions = new(); scalarOptions.ObjectSources["Scalar"] = amounts;
ReportDataTable scalarTable = await new ObjectDataSourceResolver().ResolveAsync(scalar, scalarOptions);
if (scalarTable.Rows.Count != 2 || scalarTable.Rows[0].Get("Value") is not null || !Equals(scalarTable.Rows[1].Get("Value"), amounts[1]))
    throw new InvalidOperationException("AOT标量Value金额或null丢失。");
scalarOptions.ObjectSources["Scalar"] = "AOT整段字符串";
ReportDataRow stringValue = (await new ObjectDataSourceResolver().ResolveAsync(scalar, scalarOptions)).Rows.Single();
if (!Equals(stringValue.Get("Value"), "AOT整段字符串") || stringValue.TryGet("Length", out _))
    throw new InvalidOperationException("AOT字符串未按整段Value读取。");
byte[] payload = [1, 2, 3]; scalarOptions.ObjectSources["Scalar"] = new[] { payload };
if (!ReferenceEquals((await new ObjectDataSourceResolver().ResolveAsync(scalar, scalarOptions)).Rows.Single().Get("Value"), payload))
    throw new InvalidOperationException("AOT二进制行错误展开或改变所有权。");
scalarOptions.ObjectSources["Scalar"] = new[] { ScalarStatus.Booked };
if (!Equals((await new ObjectDataSourceResolver().ResolveAsync(scalar, scalarOptions)).Rows.Single().Get("Value"), ScalarStatus.Booked))
    throw new InvalidOperationException("AOT枚举原类型丢失。");
scalarOptions.ObjectSources["Scalar"] = new[] { new UnknownAmount(1m) };
bool structRejected = false;
try { await new ObjectDataSourceResolver().ResolveAsync(scalar, scalarOptions); }
catch (ReportDataSourceException exception) when (exception.Message.Contains("显式投影", StringComparison.Ordinal)) { structRejected = true; }
if (!structRejected) throw new InvalidOperationException("AOT未知业务结构体错误地被当作已知标量。");
Console.WriteLine("Native AOT scalar Value: passed; array schema/decimal/null/string/binary/enum; unknown struct: explicitly rejected; no device access.");

options.ObjectSources["Rows"] = new[] { new Order("不应反射", 1m) };
bool rejected = false;
try { await new ObjectDataSourceResolver().ResolveAsync(definition, options); }
catch (ReportDataSourceException exception) when (exception.Message.Contains("显式投影", StringComparison.Ordinal)) { rejected = true; }
if (!rejected) throw new InvalidOperationException("AOT未映射业务对象没有被明确拒绝。");
Console.WriteLine("Native AOT object projection: passed; unmapped reflection: explicitly rejected; printing: not invoked.");

// 复杂集合的新增JIT发现不能绕过AOT边界；检查发生在任何业务getter和集合读取之前。
bool graphRejected = false;
try { ObjectDataGraph.Create(new[] { new AotContainer() }, "Orders", maximumDepth: 3); }
catch (ReportDataSourceException error) when (error.Message.Contains("无动态代码", StringComparison.Ordinal)) { graphRejected = true; }
if (!graphRejected || AotContainer.Reads != 0) throw new InvalidOperationException("AOT复杂对象图未在业务读取前明确拒绝。");

// 字段字典循环仍使用同一行缓存，不因为与集合共享缓存而启用未知DTO反射。
Dictionary<string, object?> customer = new() { ["Amount"] = 12345678901234567890.12345678m };
Dictionary<string, object?> header = new() { ["Customer"] = customer }; customer["Owner"] = header;
ReportDataSource cycle = new() { Name = "Cycle", Fields = [new() { Name = "Money", Path = "Customer.Amount" }, new() { Name = "Again", Path = "Customer.Owner.Customer.Amount" }] };
ReportDataResolveOptions cycleOptions = new(); cycleOptions.ObjectSources["Cycle"] = new[] { header };
ReportDataRow cycleRow = (await new ObjectDataSourceResolver().ResolveAsync(cycle, cycleOptions)).Rows.Single();
if (!Equals(cycleRow.Get("Money"), 12345678901234567890.12345678m) || !Equals(cycleRow.Get("Money"), cycleRow.Get("Again")))
    throw new InvalidOperationException("AOT字段字典循环或共享成员缓存不正确。");
Console.WriteLine("Native AOT complex graph guard/cache: passed; graph discovery rejected before getters; cyclic explicit dictionary paths preserve decimal; no device access.");

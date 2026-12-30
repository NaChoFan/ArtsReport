# Native AOT 宿主数据覆盖探针

此控制台只引用数据层，验证真实原生程序中，宿主显式对象投影和JSON正文可以覆盖模板SQL数据源。它不是打印动态库，也不证明Integration.Report或Roslyn在Native AOT中可运行。

仓库根目录执行（Windows x64，需Native AOT工具链）：

```powershell
dotnet publish samples/native/object-source-aot/ObjectSourceAot.csproj -c Release -r win-x64 --self-contained true -o .artifacts/object-source-aot -m:1
& ./.artifacts/object-source-aot/ObjectSourceAot.exe
```

程序必须满足`RuntimeFeature.IsDynamicCodeSupported=false`，普通`dotnet run`会明确拒绝，不能算AOT验收。探针检查：

- 显式投影只读取选定属性，未投影且会抛异常的业务属性不能被反射访问。
- 未映射业务对象在AOT中明确拒绝，不静默丢字段。
- 对象与JSON分别覆盖SQL源，数据库连接创建次数为0，原Kind、Source和Query不被改写。
- JSON中的`9007199254740993.25`按声明Decimal直接读为精确金额，不经过double。
- 模板显式Path可读取嵌套字段字典/仅泛型字典根行，保留Decimal/null；嵌套未知DTO继续明确拒绝，不暗中启用反射。
- 简单类型序列通过Value列读取，已知标量数组发现架构/可空Decimal精度与null、整段字符串、单行byte[]和枚举保持原值，未知业务结构体依然拒绝。

- 在读取复杂容器的属性前拒绝不支持的对象图。字段字典存在循环引用时，仍可按指定路径读取精确的 Decimal 值。

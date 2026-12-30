# 嵌套参数最小DLL示例

不启动Demo/HTTP/桌面、不查询打印机；加载合成模板、按完整路径传Decimal、实际准备输出CSV，再三格式保存并以新实例验证默认值未被运行值替换。

```powershell
dotnet run --project samples/integration-nested-parameters/NestedParameters.csproj -c Release -p:ArtsReportDllDirectory=<本阶段产品DLL目录>
```

先构建本阶段产品，或指定同一阶段、包含16个显式引用产品程序集的输出目录。不要用测试目录通配引用；项目只挑选需要的产品DLL。旧.84试用包不含新的参数子集合，不适用于本示例。

完整中文步骤在Program.cs，参数树与商业接口差异见docs/nested-parameters.md。这里只验证无窗口接入，不代表目标机器、真实医院字段或设备出纸验收。

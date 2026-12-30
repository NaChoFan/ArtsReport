# 无UI宿主接入验证

在仓库根目录执行，需要本机 .NET SDK。此样例与 Demo 交付包的 IntegrationCheck 一样，从 NuGet.org 引用 `ArtsReport.Integration` 预览版 `0.1.0-preview.10`。

```powershell
dotnet run --project samples/integration/HostIntegrationSmoke.csproj -- demo/templates/sales.artsreport.json samples/integration/orders.json Items .artifacts/integration-check/sales.html
```

最后一个参数后缀可选html/pdf/xlsx/docx/csv/svg/png。输出文件必须是新路径，不覆盖旧结果；参数数量不符退出2，失败退出1，成功退出0。可改用自己的JSON/XML/FRX及脱敏JSON文件，数据源名必须是模板中已启用的Name。

只执行加载、宿主JSON注册、参数和导出，不执行模板脚本，不打开预览窗口，不枚举打印机，不提交打印。其他没有被显式绑定的数据源仍可能按模板配置访问文件或数据库；只使用已审核模板。本样例不是模板安全沙箱或真实系统验收。

orders.json包含超出double精确整数范围的Decimal金额，用于检查数据传输精度；HTTP/JavaScript宿主必须注意在到达引擎前就可能发生的Number舍入，不能先JSON.parse成Number再声称金额原文未变。

固定设置的Customer、Caption仅服务示例模板；真实系统应替换为经授权的业务参数。数据查询/租户过滤由宿主负责，不自动重演模板SQL。

完整接入、设计回传、安全及打印边界见[对接文档](../../docs/integration-guide.md)。

拿到完整demo交付包时可直接运行IntegrationCheck/HostIntegrationSmoke.exe，不需要.NET SDK；项目源码构建命令仍需完整仓库。包内验证脚本的ApplicationDll参数也接受自包含EXE，并必须指定包外的新OutputDirectory，不能把验证输出写入已封装的交付目录。

## 可重复验收

```powershell
dotnet publish samples/integration/HostIntegrationSmoke.csproj -c Release -o .artifacts/integration-smoke-app -m:1
./samples/integration/verify.ps1 -ApplicationDll .artifacts/integration-smoke-app/HostIntegrationSmoke.dll
```

脚本串行执行已构建的CLI，不再次触发构建，每次使用新隔离目录。验证7种输出、HTML/CSV金额、基础文件签名/Office部件及6种失败场景，已有结果不能被覆盖。PDF/PNG签名和ZIP部件检查不是视觉/Office或真实打印验收；脚本不调用打印。

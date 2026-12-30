# 桌面、Web 与 SQL 参数示例回归

在仓库根目录运行 `dotnet test tests/Demo.Integration.Tests/Demo.Integration.Tests.csproj -c Release`。

[桌面示例](Desktop/SalesDesignDataTests.cs) 用 `LoadOrCreateAsync` 打开销售清单、空白模板或新建 FRX 草稿，验证保存前不创建文件、单价字段能显示两行商品的价格，且模板不包含商品行。

Web 测试使用随机本机端口，核对五个按钮、设计器静态资源、JSON / XML / FRX 预览、外部取数保护和跨站打印拦截。打印接口仅接收不具备打印条件的请求，不向设备提交。

[订单示例](../../demo/SqlParameters/) 使用随附的只读 SQLite 库。集成测试通过 `SetParameter` 设置订单号和最少数量，核对设计预览、打印页、空结果和模板默认值，并验证修改 SQL 后会重新取数。[设计数据测试](SqlParameters/DesignDataTests.cs) 还覆盖离线注入、缺表、空表、空值、查询结果列和保存隔离。打印替身核对布局作业及其页面，不访问系统队列。运行这些测试无需安装桌面框架或数据库服务。

连接测试读取 [sales.db](../../demo/SqlParameters/sales.db)，核对连接、`OrderItems` 的 5 个表字段、`Items` 的 3 个查询字段及其他数据库路径的拒绝行为。发布后可在 [设计器](../../demo/README.md#在设计器测试-sqlite-连接) 复查同一流程。

`node --test tests/demo/direct-events.test.mjs` 另行核对各端按钮的数据集注入、报表参数名、模板表达式和 SQL 占位符。

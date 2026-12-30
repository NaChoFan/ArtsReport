using System.Data.Common;
using System.Net;
using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Data.Database;
using ArtsReport.Data.Providers;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Serialization;
using Microsoft.Data.Sqlite;

namespace ArtsReport.Tests.Data;

/// <summary>验证五大数据库驱动适配、连接串构造、元数据探测、Integration 运行期直连及设计器导入预览全链路。</summary>
public sealed class DatabaseProvidersTests
{
    /// <summary>显式创建的五种方言不需要安装目标数据库驱动即可生成元数据和查询 SQL。</summary>
    [Fact]
    public void BuiltInRegistrySupportsAllFiveDialectsWithoutOpeningConnections()
    {
        DatabaseProviderRegistry registry = BuiltInDatabaseProviders.CreateDefaultRegistry();
        Assert.Equal(5, registry.RegisteredKinds.Count);

        VerifyProvider(registry, "MsSqlDataConnection", DatabaseProviderKind.SqlServer, "SELECT * FROM [dbo].[Orders]");
        VerifyProvider(registry, "MySqlDataConnection", DatabaseProviderKind.MySql, "SELECT * FROM `demo`.`Orders`", "demo");
        VerifyProvider(registry, "PostgresDataConnection", DatabaseProviderKind.PostgreSql, "SELECT * FROM \"public\".\"Orders\"", "public");
        VerifyProvider(registry, "SQLiteDataConnection", DatabaseProviderKind.Sqlite, "SELECT * FROM \"Orders\"", null);
        VerifyProvider(registry, "OracleDataConnection", DatabaseProviderKind.Oracle, "SELECT * FROM \"APP\".\"Orders\"", "APP");

        // 常见简称与驱动别名同样应可识别
        Assert.Equal(DatabaseProviderKind.SqlServer, registry.GetRequired("sqlserver").Kind);
        Assert.Equal(DatabaseProviderKind.MySql, registry.GetRequired("mariadb").Kind);
        Assert.Equal(DatabaseProviderKind.PostgreSql, registry.GetRequired("npgsql").Kind);
        Assert.Equal(DatabaseProviderKind.Sqlite, registry.GetRequired("sqlite3").Kind);
        Assert.Equal(DatabaseProviderKind.Oracle, registry.GetRequired("oracle").Kind);
    }

    /// <summary>每种适配器都将原始连接串交给宿主，直接返回宿主提供的连接替身。</summary>
    [Fact]
    public void AdaptersPassTheOriginalConnectionStringToTheHost()
    {
        // 未打开的空连接只用于检查对象身份，不解析其他数据库的连接串。
        using var stub = new SqliteConnection();
        var calls = new List<string>();
        DbConnection CreateConnection(string value)
        {
            calls.Add(value);
            return stub;
        }

        IDatabaseProviderFactory[] factories =
        [
            new SqlServerProviderFactory(CreateConnection),
            new MySqlProviderFactory(CreateConnection),
            new PostgreSqlProviderFactory(CreateConnection),
            new SqliteProviderFactory(CreateConnection),
            new OracleProviderFactory(CreateConnection),
        ];
        foreach (var factory in factories)
        {
            calls.Clear();
            string value = $"Provider={factory.ProviderName};Host=sample;";
            Assert.Same(stub, factory.CreateConnection(value));
            Assert.Equal(value, Assert.Single(calls));
        }
    }

    /// <summary>无参方言工厂在创建连接时才查询宿主注册表，测试结束后恢复此前的 ADO.NET 注册。</summary>
    [Fact]
    public void ParameterlessDialectUsesTheHostAdoNetRegistration()
    {
        const string name = "Microsoft.Data.Sqlite";
        const string connectionString = "Data Source=:memory:";
        var dialect = new SqliteProviderFactory();
        DbProviderFactories.TryGetFactory(name, out DbProviderFactory? previous);
        try
        {
            DbProviderFactories.UnregisterFactory(name);
            Assert.Throws<ReportDataSourceException>(() => dialect.CreateConnection(connectionString));

            DbProviderFactories.RegisterFactory(name, SqliteFactory.Instance);
            using DbConnection connection = dialect.CreateConnection(connectionString);
            Assert.IsType<SqliteConnection>(connection);
            Assert.Equal(connectionString, connection.ConnectionString);
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        }
        finally
        {
            if (previous is null) DbProviderFactories.UnregisterFactory(name);
            else DbProviderFactories.RegisterFactory(name, previous);
        }
    }

    /// <summary>宿主工厂始终优先，模板可只给出逻辑连接名，不提供真实连接字符串。</summary>
    /// <param name="allowTemplateConnections">是否同时允许按模板建立连接。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostConnectionFactoryTakesPrecedenceWithoutTemplateCredentials(bool allowTemplateConnections)
    {
        var document = BuildPatientReportTemplate("SQLiteDataConnection", string.Empty, null);
        document.DataSources[0].Query = "SELECT 1 AS Id, '宿主数据' AS FullName, 3.50 AS Fee";
        using Report report = new();
        await report.LoadContentAsync(await SerializeReportAsync(document), "host.artsreport.json");
        report.EnableDatabaseConnections = allowTemplateConnections;
        report.DatabaseProviders.Register(new SqliteProviderFactory(_ => throw new InvalidOperationException("不得使用模板驱动。")));
        report.CreateDbConnection = (source, connection) =>
        {
            Assert.Equal("Patients", source.Name);
            Assert.Equal("HisDb", connection?.Name);
            return new SqliteConnection("Data Source=:memory:");
        };

        RenderResult result = await report.RenderAsync(RenderFormat.Html);
        Assert.Contains("宿主数据", WebUtility.HtmlDecode(Encoding.UTF8.GetString(result.Content)));
    }

    /// <summary>可视化连接表单与连接字符串双向构造、解析与密码脱敏对五大数据库均应准确。</summary>
    [Fact]
    public void ConnectionStringHelperRoundTripsAndMasksSecretsAcrossAllFiveProviders()
    {
        foreach (DatabaseProviderDescriptor descriptor in DatabaseProviderCatalog.All)
        {
            DatabaseConnectionFormModel form = new()
            {
                Kind = descriptor.Kind,
                Host = "10.0.0.8",
                Port = descriptor.DefaultPort?.ToString() ?? string.Empty,
                Database = descriptor.Kind == DatabaseProviderKind.Oracle ? "HISDB" : "ReportDb",
                FilePath = @"D:\Data\sample.db",
                UserName = "reporter",
                Password = "TopSecret#123",
            };

            string built = DatabaseConnectionStringHelper.Build(form);
            Assert.False(string.IsNullOrWhiteSpace(built));

            DatabaseConnectionFormModel parsed = DatabaseConnectionStringHelper.Parse(descriptor.Kind, built);
            if (descriptor.Kind == DatabaseProviderKind.Sqlite)
            {
                Assert.Equal(@"D:\Data\sample.db", parsed.FilePath);
            }
            else
            {
                Assert.Equal("10.0.0.8", parsed.Host);
                Assert.Equal(form.Database, parsed.Database);
                Assert.Equal("reporter", parsed.UserName);
                Assert.Equal("TopSecret#123", parsed.Password);

                string masked = DatabaseConnectionStringHelper.MaskSecrets(built);
                Assert.DoesNotContain("TopSecret#123", masked, StringComparison.Ordinal);
                Assert.Contains("******", masked, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>端到端验证 SQLite 真实建库、元数据探测、代理分发、Integration 直连渲染与设计器导表预览。</summary>
    [Fact]
    public async Task EndToEndSqliteMetadataRuntimeRenderingAndDesignerWorkflowWorks()
    {
        string dbFile = Path.Combine(Path.GetTempPath(), $"artsreport-db-test-{Guid.NewGuid():N}.db");
        string connString = $"Data Source={dbFile};Pooling=False;";
        try
        {
            await SeedSampleSqliteAsync(connString);

            var sqlite = new SqliteProviderFactory(cs => new SqliteConnection(cs));
            var registry = new DatabaseProviderRegistry().Register(sqlite);
            DatabaseMetadataService metadata = new(registry);
            DatabaseActionDispatcher dispatcher = new(metadata);

            // 1. 连接测试、表/视图探测、列架构与受限预览
            DatabaseConnectionTestResult testResult = await metadata.TestConnectionAsync("SQLiteDataConnection", connString);
            Assert.True(testResult.Success, testResult.Message);
            Assert.False(string.IsNullOrWhiteSpace(testResult.ServerVersion));

            IReadOnlyList<DatabaseTableInfo> tables = await metadata.ListTablesAsync("SQLiteDataConnection", connString);
            Assert.Contains(tables, item => item.Name == "Patients" && item.Kind == "Table");
            Assert.Contains(tables, item => item.Name == "ActivePatients" && item.Kind == "View");

            IReadOnlyList<DatabaseColumnInfo> columns = await metadata.ListColumnsAsync("SQLiteDataConnection", connString, null, "Patients");
            Assert.Contains(columns, col => col.Name == "Id" && col.ClrTypeName == "System.Int32");
            Assert.Contains(columns, col => col.Name == "FullName" && col.ClrTypeName == "System.String");
            Assert.Contains(columns, col => col.Name == "Fee" && col.ClrTypeName == "System.Decimal");

            DatabaseQueryPreviewResult preview = await metadata.PreviewQueryAsync(new DatabaseQueryPreviewRequest
            {
                Provider = "SQLiteDataConnection",
                ConnectionString = connString,
                Query = "SELECT Id, FullName, Fee FROM Patients WHERE Fee >= @minFee ORDER BY Id",
                Parameters = [new ReportDataParameter { Name = "@minFee", DataType = "Decimal", DefaultValue = "20" }],
                MaxRows = 1,
            });
            Assert.Equal(3, preview.Columns.Count);
            Assert.Single(preview.Rows);
            Assert.True(preview.Truncated);
            Assert.Equal("张三", preview.Rows[0]["FullName"]);

            // 2. Integration.Report 运行期直连安全边界与真实渲染
            string reportJson = await SerializeReportAsync(BuildPatientReportTemplate("SQLiteDataConnection", connString, null));
            using (Report blockedReport = new())
            {
                await blockedReport.LoadContentAsync(reportJson, "patients.artsreport.json");
                // 注册方言不会自动授予模板访问数据库的权限。
                Assert.Empty(blockedReport.DatabaseProviders.RegisteredKinds);
                Assert.False(blockedReport.EnableDatabaseConnections);
                blockedReport.DatabaseProviders.Register(sqlite);
                await Assert.ThrowsAsync<ReportDataSourceException>(() => blockedReport.PrepareAsync());
            }

            using (Report missingProvider = new())
            {
                await missingProvider.LoadContentAsync(reportJson, "patients.artsreport.json");
                missingProvider.EnableDatabaseConnections = true;
                Assert.Empty(missingProvider.DatabaseProviders.RegisteredKinds);
                await Assert.ThrowsAsync<ReportDataSourceException>(() => missingProvider.PrepareAsync());
            }

            using (Report liveReport = new())
            {
                await liveReport.LoadContentAsync(reportJson, "patients.artsreport.json");
                liveReport.DatabaseProviders.Register(sqlite);
                liveReport.EnableDatabaseConnections = true;
                RenderResult htmlResult = await liveReport.RenderAsync(RenderFormat.Html);
                string html = WebUtility.HtmlDecode(Encoding.UTF8.GetString(htmlResult.Content));
                Assert.Contains("张三", html);
                Assert.Contains("李四", html);
            }

            // 通过 ConnectionStringExpression 参数化传入连接字符串同样可行
            string exprJson = await SerializeReportAsync(BuildPatientReportTemplate("SQLiteDataConnection", string.Empty, "[Parameters.DbConn]"));
            using (Report paramReport = new())
            {
                await paramReport.LoadContentAsync(exprJson, "patients-expr.artsreport.json");
                paramReport.DatabaseProviders.Register(sqlite);
                paramReport.EnableDatabaseConnections = true;
                paramReport.SetParameter("DbConn", connString);
                RenderResult htmlResult = await paramReport.RenderAsync(RenderFormat.Html);
                string html = WebUtility.HtmlDecode(Encoding.UTF8.GetString(htmlResult.Content));
                Assert.Contains("张三", html);
            }

            // 3. 设计器全链路（通过 DatabaseProxyInvoker 接 Dispatcher）
            DesignerState state = new()
            {
                DatabaseProxyInvoker = (action, payload, ct) => dispatcher.DispatchJsonAsync(action, payload, ct),
            };
            state.AddDataConnection();
            ReportDataConnection conn = state.Report.DataConnections[0];
            state.UpdateDataConnection(conn, item =>
            {
                item.Provider = "SQLiteDataConnection";
                item.ConnectionString = connString;
            });

            DatabaseConnectionTestResult designerTest = await state.TestDatabaseConnectionAsync(conn);
            Assert.True(designerTest.Success);

            IReadOnlyList<DatabaseTableInfo> designerTables = await state.ListDatabaseTablesAsync(conn);
            DatabaseTableInfo patientsTable = Assert.Single(designerTables, t => t.Name == "Patients");
            DatabaseColumnsResponse colSchema = await state.ListDatabaseColumnsAsync(conn, patientsTable.Schema, patientsTable.Name);

            IReadOnlyList<string> importedNames = state.ImportDatabaseTables(conn, [(patientsTable, colSchema)]);
            Assert.Single(importedNames, "Patients");
            ReportDataSource importedSource = Assert.Single(state.Report.DataSources, s => s.Name == "Patients");
            Assert.Equal(ReportDataSourceKind.Sql, importedSource.Kind);
            Assert.Equal(conn.Name, importedSource.ConnectionName);
            Assert.Equal(3, importedSource.Fields.Count);

            DatabaseQueryPreviewResult sqlPreview = await state.PreviewSqlDataSourceAsync(importedSource, maxRows: 50);
            Assert.Equal(2, sqlPreview.Rows.Count);

            // 灌入为 F5 设计器预览数据后可直接生成含真实库记录的 HTML
            state.Report.DataSources.RemoveAll(s => s.Name != "Patients");
            ReportBand dataBand = state.Report.Pages[0].Bands.First(b => b.Kind == ReportBandKind.Data);
            dataBand.DataSourceName = "Patients";
            dataBand.Components.Add(new TextObject { Name = "TxtPatient", Text = "[Patients.FullName]", Width = 60, Height = 10 });
            bool loaded = await state.ApplyDatabasePreviewDataAsync(importedSource, sqlPreview);
            Assert.True(loaded);

            string designerPreviewHtml = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
            Assert.Contains("张三", designerPreviewHtml);
            Assert.Contains("李四", designerPreviewHtml);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbFile)) File.Delete(dbFile);
        }
    }

    /// <summary>宿主可按需精简驱动注册表，设计器刷新后仅保留宿主注册的驱动并据此确定新建连接默认驱动。</summary>
    [Fact]
    public async Task HostRegisteredProvidersDriveMetadataReportAndDesignerSelection()
    {
        DatabaseProviderRegistry registry = BuiltInDatabaseProviders.CreateDefaultRegistry();
        Assert.Equal(5, registry.GetRegisteredFactories().Count);
        Assert.True(registry.Remove(DatabaseProviderKind.Oracle));
        Assert.True(registry.Remove(DatabaseProviderKind.MySql));
        Assert.Equal(3, registry.GetRegisteredFactories().Count);

        DatabaseMetadataService metadata = new(registry);
        IReadOnlyList<DatabaseProviderInfo> listed = metadata.ListProviders();
        Assert.Equal(["MsSqlDataConnection", "PostgresDataConnection", "SQLiteDataConnection"], listed.Select(p => p.ProviderName).ToArray());

        using Report report = new();
        report.DatabaseProviders.Clear();
        report.DatabaseProviders.Register(new SqliteProviderFactory(cs => new SqliteConnection(cs)));
        IReadOnlyList<DatabaseProviderInfo> reportProviders = report.ListRegisteredDatabaseProviders();
        Assert.Single(reportProviders);
        Assert.Equal("SQLiteDataConnection", reportProviders[0].ProviderName);

        DesignerState state = new()
        {
            DatabaseProxyInvoker = (action, payload, ct) => report.ExecuteDatabaseActionAsync(action, payload, ct),
        };
        IReadOnlyList<DatabaseProviderInfo> refreshed = await state.RefreshHostDatabaseProvidersAsync();
        Assert.True(state.HostDatabaseProxyAvailable);
        Assert.True(state.HostDatabaseProvidersLoaded);
        Assert.Single(refreshed);
        Assert.Equal("SQLiteDataConnection", refreshed[0].ProviderName);
        Assert.Null(state.HostDatabaseProvidersMessage);
        Assert.False(state.HasUnsavedChanges);

        state.AddDataConnection();
        Assert.Equal("SQLiteDataConnection", Assert.Single(state.Report.DataConnections).Provider);

        // 宿主清空驱动后，设计器应返回空清单和清晰引导提示，而非退回硬编码驱动。
        report.DatabaseProviders.Clear();
        IReadOnlyList<DatabaseProviderInfo> emptyRefreshed = await state.RefreshHostDatabaseProvidersAsync();
        Assert.True(state.HostDatabaseProxyAvailable);
        Assert.Empty(emptyRefreshed);
        Assert.Contains("未注册可用数据库驱动", state.HostDatabaseProvidersMessage);
    }

    private static void VerifyProvider(
        DatabaseProviderRegistry registry,
        string providerName,
        DatabaseProviderKind expectedKind,
        string expectedDefaultSelect,
        string? schema = "dbo")
    {
        IDatabaseProviderFactory factory = registry.GetRequired(providerName);
        Assert.Equal(expectedKind, factory.Kind);
        Assert.False(string.IsNullOrWhiteSpace(factory.BuildListTablesSql()));
        (string colSql, _) = factory.BuildListColumnsSql(schema, "Orders");
        Assert.False(string.IsNullOrWhiteSpace(colSql));
        Assert.Equal(expectedDefaultSelect, factory.BuildDefaultSelectSql(schema, "Orders"));
    }

    private static async Task SeedSampleSqliteAsync(string connString)
    {
        await using SqliteConnection conn = new(connString);
        await conn.OpenAsync();
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE Patients (
                Id INTEGER PRIMARY KEY,
                FullName TEXT NOT NULL,
                Fee NUMERIC(10,2) NOT NULL
            );
            CREATE VIEW ActivePatients AS SELECT Id, FullName FROM Patients;
            INSERT INTO Patients (Id, FullName, Fee) VALUES (1, '张三', 35.50), (2, '李四', 88.00);
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> SerializeReportAsync(ReportDocument document)
    {
        using MemoryStream stream = new();
        await new ReportTemplateService().SaveAsync(stream, "template.artsreport.json", document);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static ReportDocument BuildPatientReportTemplate(string provider, string connString, string? connExpression) => new()
    {
        Name = "患者清单",
        DataConnections =
        [
            new ReportDataConnection
            {
                Name = "HisDb",
                Provider = provider,
                ConnectionString = connString,
                ConnectionStringExpression = connExpression,
                Enabled = true,
            }
        ],
        DataSources =
        [
            new ReportDataSource
            {
                Name = "Patients",
                Kind = ReportDataSourceKind.Sql,
                ConnectionName = "HisDb",
                Query = "SELECT Id, FullName, Fee FROM Patients ORDER BY Id",
                Enabled = true,
                Fields =
                [
                    new ReportDataField { Name = "Id", DataType = "System.Int32", Enabled = true },
                    new ReportDataField { Name = "FullName", DataType = "System.String", Enabled = true },
                    new ReportDataField { Name = "Fee", DataType = "System.Decimal", Enabled = true },
                ],
            }
        ],
        Pages =
        [
            new ReportPage
            {
                Name = "Page1",
                Bands =
                [
                    new ReportBand
                    {
                        Name = "Data1",
                        Kind = ReportBandKind.Data,
                        DataSourceName = "Patients",
                        Height = 12,
                        Components =
                        [
                            new TextObject { Name = "TxtName", Text = "[Patients.FullName]", Width = 80, Height = 10 }
                        ]
                    }
                ]
            }
        ]
    };
}

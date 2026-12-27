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
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace ArtsReport.Tests.Data;

/// <summary>验证五大数据库驱动适配、连接串构造、元数据探测、Integration 运行期直连及设计器导入预览全链路。</summary>
public sealed class DatabaseProvidersTests
{
    /// <summary>默认注册表必须完整包含 SQL Server、MySQL、PostgreSQL、SQLite、Oracle 五大驱动并正确生成方言 SQL。</summary>
    [Fact]
    public void BuiltInRegistrySupportsAllFiveDatabasesWithNativeConnectionsAndDialects()
    {
        DatabaseProviderRegistry registry = BuiltInDatabaseProviders.CreateDefaultRegistry();
        Assert.Equal(5, registry.RegisteredKinds.Count);

        VerifyProvider<SqlConnection>(registry, "MsSqlDataConnection", DatabaseProviderKind.SqlServer, "Server=127.0.0.1;Database=Demo;", "SELECT * FROM [dbo].[Orders]");
        VerifyProvider<MySqlConnection>(registry, "MySqlDataConnection", DatabaseProviderKind.MySql, "Server=127.0.0.1;Port=3306;Database=demo;", "SELECT * FROM `demo`.`Orders`", "demo");
        VerifyProvider<NpgsqlConnection>(registry, "PostgresDataConnection", DatabaseProviderKind.PostgreSql, "Host=127.0.0.1;Port=5432;Database=demo;", "SELECT * FROM \"public\".\"Orders\"", "public");
        VerifyProvider<SqliteConnection>(registry, "SQLiteDataConnection", DatabaseProviderKind.Sqlite, "Data Source=:memory:;", "SELECT * FROM \"Orders\"", null);
        VerifyProvider<OracleConnection>(registry, "OracleDataConnection", DatabaseProviderKind.Oracle, "Data Source=127.0.0.1:1521/ORCL;User Id=sys;Password=pwd;", "SELECT * FROM \"APP\".\"Orders\"", "APP");

        // 常见简称与驱动别名同样应可识别
        Assert.Equal(DatabaseProviderKind.SqlServer, registry.GetRequired("sqlserver").Kind);
        Assert.Equal(DatabaseProviderKind.MySql, registry.GetRequired("mariadb").Kind);
        Assert.Equal(DatabaseProviderKind.PostgreSql, registry.GetRequired("npgsql").Kind);
        Assert.Equal(DatabaseProviderKind.Sqlite, registry.GetRequired("sqlite3").Kind);
        Assert.Equal(DatabaseProviderKind.Oracle, registry.GetRequired("oracle").Kind);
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

            DatabaseProviderRegistry registry = BuiltInDatabaseProviders.CreateDefaultRegistry();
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
                // 默认关闭 EnableDatabaseConnections，绝不私自连库
                await Assert.ThrowsAsync<ReportDataSourceException>(() => blockedReport.PrepareAsync());
            }

            using (Report liveReport = new())
            {
                await liveReport.LoadContentAsync(reportJson, "patients.artsreport.json");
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

    private static void VerifyProvider<TConnection>(
        DatabaseProviderRegistry registry,
        string providerName,
        DatabaseProviderKind expectedKind,
        string sampleConnectionString,
        string expectedDefaultSelect,
        string? schema = "dbo")
        where TConnection : DbConnection
    {
        IDatabaseProviderFactory factory = registry.GetRequired(providerName);
        Assert.Equal(expectedKind, factory.Kind);
        using DbConnection connection = factory.CreateConnection(sampleConnectionString);
        Assert.IsType<TConnection>(connection);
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

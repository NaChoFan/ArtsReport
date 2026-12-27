using System.Data.Common;
using System.Globalization;

namespace ArtsReport.Data.Database;

/// <summary>
/// 表示用于可视化连接表单的结构化数据库连接参数。
/// </summary>
public sealed class DatabaseConnectionFormModel
{
    /// <summary>获取或设置目标数据库种类。</summary>
    public DatabaseProviderKind Kind { get; set; } = DatabaseProviderKind.SqlServer;

    /// <summary>获取或设置数据库服务器主机地址。</summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>获取或设置服务端口；留空时使用数据库默认端口。</summary>
    public string Port { get; set; } = string.Empty;

    /// <summary>获取或设置数据库名（Oracle 下为 Service Name / SID）。</summary>
    public string Database { get; set; } = string.Empty;

    /// <summary>获取或设置 SQLite 数据库文件路径（可为 :memory:）。</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>获取或设置登录用户名。</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>获取或设置登录密码。</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>获取或设置附加的键值对参数，例如 <c>TrustServerCertificate=True</c>。</summary>
    public string AdditionalParameters { get; set; } = string.Empty;
}

/// <summary>
/// 提供五大数据库标准连接字符串的双向构造、解析与密码脱敏工具，供设计器表单与宿主共用。
/// </summary>
public static class DatabaseConnectionStringHelper
{
    /// <summary>按结构化表单参数生成目标数据库的标准连接字符串。</summary>
    /// <param name="form">可视化连接参数。</param>
    /// <returns>可直接供对应 ADO.NET 驱动使用的连接字符串。</returns>
    public static string Build(DatabaseConnectionFormModel form)
    {
        ArgumentNullException.ThrowIfNull(form);
        DbConnectionStringBuilder builder = new();
        string host = string.IsNullOrWhiteSpace(form.Host) ? "127.0.0.1" : form.Host.Trim();
        string port = form.Port.Trim();
        string database = form.Database.Trim();
        string user = form.UserName.Trim();
        string password = form.Password;

        switch (form.Kind)
        {
            case DatabaseProviderKind.SqlServer:
                builder["Server"] = string.IsNullOrEmpty(port) ? host : $"{host},{port}";
                if (!string.IsNullOrEmpty(database)) builder["Database"] = database;
                if (!string.IsNullOrEmpty(user))
                {
                    builder["User Id"] = user;
                    builder["Password"] = password;
                }
                else
                {
                    builder["Integrated Security"] = "True";
                }
                builder["TrustServerCertificate"] = "True";
                break;

            case DatabaseProviderKind.MySql:
                builder["Server"] = host;
                builder["Port"] = string.IsNullOrEmpty(port) ? "3306" : port;
                if (!string.IsNullOrEmpty(database)) builder["Database"] = database;
                if (!string.IsNullOrEmpty(user)) builder["User ID"] = user;
                if (!string.IsNullOrEmpty(password)) builder["Password"] = password;
                break;

            case DatabaseProviderKind.PostgreSql:
                builder["Host"] = host;
                builder["Port"] = string.IsNullOrEmpty(port) ? "5432" : port;
                if (!string.IsNullOrEmpty(database)) builder["Database"] = database;
                if (!string.IsNullOrEmpty(user)) builder["Username"] = user;
                if (!string.IsNullOrEmpty(password)) builder["Password"] = password;
                break;

            case DatabaseProviderKind.Sqlite:
                builder["Data Source"] = string.IsNullOrWhiteSpace(form.FilePath) ? ":memory:" : form.FilePath.Trim();
                break;

            case DatabaseProviderKind.Oracle:
                string oraclePort = string.IsNullOrEmpty(port) ? "1521" : port;
                string service = string.IsNullOrEmpty(database) ? "ORCL" : database;
                builder["Data Source"] = $"{host}:{oraclePort}/{service}";
                if (!string.IsNullOrEmpty(user)) builder["User Id"] = user;
                if (!string.IsNullOrEmpty(password)) builder["Password"] = password;
                break;
        }

        ApplyAdditionalParameters(builder, form.AdditionalParameters);
        return builder.ConnectionString;
    }

    /// <summary>尝试将现有连接字符串解析为可视化表单模型，解析失败时返回带默认值的安全表单。</summary>
    /// <param name="kind">目标数据库种类。</param>
    /// <param name="connectionString">原始连接字符串。</param>
    /// <returns>结构化连接参数。</returns>
    public static DatabaseConnectionFormModel Parse(DatabaseProviderKind kind, string? connectionString)
    {
        DatabaseConnectionFormModel form = new()
        {
            Kind = kind,
            Port = DatabaseProviderCatalog.GetDescriptor(kind).DefaultPort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        };
        if (string.IsNullOrWhiteSpace(connectionString)) return form;

        DbConnectionStringBuilder builder = new();
        try { builder.ConnectionString = connectionString; }
        catch (ArgumentException) { return form; }

        HashSet<string> consumed = new(StringComparer.OrdinalIgnoreCase);
        string? Take(params string[] keys)
        {
            foreach (string key in keys)
            {
                if (builder.TryGetValue(key, out object? value) && value is not null)
                {
                    consumed.Add(key);
                    return Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
                }
            }
            return null;
        }

        if (kind == DatabaseProviderKind.Sqlite)
        {
            form.FilePath = Take("Data Source", "DataSource", "Filename") ?? string.Empty;
        }
        else if (kind == DatabaseProviderKind.Oracle)
        {
            string dataSource = Take("Data Source", "DataSource") ?? string.Empty;
            ParseOracleDataSource(dataSource, form);
            form.UserName = Take("User Id", "User ID", "Uid", "User") ?? string.Empty;
            form.Password = Take("Password", "Pwd") ?? string.Empty;
        }
        else
        {
            string? server = Take("Server", "Host", "Data Source", "Addr", "Address");
            if (!string.IsNullOrEmpty(server))
            {
                if (kind == DatabaseProviderKind.SqlServer && server.Contains(',', StringComparison.Ordinal))
                {
                    string[] parts = server.Split(',', 2);
                    form.Host = parts[0].Trim();
                    form.Port = parts[1].Trim();
                }
                else
                {
                    form.Host = server;
                }
            }

            string? explicitPort = Take("Port");
            if (!string.IsNullOrEmpty(explicitPort)) form.Port = explicitPort;
            form.Database = Take("Database", "Initial Catalog") ?? string.Empty;
            form.UserName = Take("User Id", "User ID", "Username", "Uid", "User") ?? string.Empty;
            form.Password = Take("Password", "Pwd") ?? string.Empty;
            if (kind == DatabaseProviderKind.SqlServer)
            {
                Take("TrustServerCertificate", "Integrated Security");
            }
        }

        List<string> extras = [];
        foreach (string key in builder.Keys)
        {
            if (consumed.Contains(key)) continue;
            extras.Add($"{key}={builder[key]}");
        }
        form.AdditionalParameters = string.Join(";", extras);
        return form;
    }

    /// <summary>对连接字符串中的密码字段做脱敏处理，适用于日志或错误诊断展示。</summary>
    /// <param name="connectionString">原始连接字符串。</param>
    /// <returns>密码已替换为星号的连接字符串。</returns>
    public static string MaskSecrets(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return string.Empty;
        DbConnectionStringBuilder builder = new();
        try { builder.ConnectionString = connectionString; }
        catch (ArgumentException) { return "***"; }

        foreach (string key in builder.Keys.Cast<string>().ToArray())
        {
            if (key.Contains("password", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "pwd", StringComparison.OrdinalIgnoreCase))
                builder[key] = "******";
        }
        return builder.ConnectionString;
    }

    private static void ParseOracleDataSource(string dataSource, DatabaseConnectionFormModel form)
    {
        if (string.IsNullOrWhiteSpace(dataSource)) return;
        int slash = dataSource.IndexOf('/', StringComparison.Ordinal);
        string hostPort = slash >= 0 ? dataSource[..slash] : dataSource;
        if (slash >= 0) form.Database = dataSource[(slash + 1)..].Trim();
        int colon = hostPort.LastIndexOf(':');
        if (colon > 0)
        {
            form.Host = hostPort[..colon].Trim();
            form.Port = hostPort[(colon + 1)..].Trim();
        }
        else if (!string.IsNullOrWhiteSpace(hostPort))
        {
            form.Host = hostPort.Trim();
        }
    }

    private static void ApplyAdditionalParameters(DbConnectionStringBuilder builder, string? additional)
    {
        if (string.IsNullOrWhiteSpace(additional)) return;
        foreach (string segment in additional.Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = segment.IndexOf('=');
            if (eq <= 0) continue;
            string key = segment[..eq].Trim();
            string value = segment[(eq + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(key)) builder[key] = value;
        }
    }
}

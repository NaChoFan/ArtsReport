namespace ArtsReport.Data.Database;

/// <summary>
/// 描述集成宿主当前已注册并向设计器公开的单个数据库驱动信息。
/// </summary>
/// <param name="ProviderName">随模板保存的标准提供程序名称，例如 <c>MsSqlDataConnection</c>。</param>
/// <param name="DisplayName">面向用户的驱动显示名称，例如 <c>SQL Server</c>。</param>
/// <param name="Kind">对应的内置数据库种类；自定义驱动可为空。</param>
/// <param name="DefaultPort">该数据库的默认服务端口；文件型或未知驱动为空。</param>
/// <param name="ConnectionStringExample">连接字符串示例占位文本。</param>
public sealed record DatabaseProviderInfo(
    string ProviderName,
    string DisplayName,
    DatabaseProviderKind? Kind,
    int? DefaultPort,
    string ConnectionStringExample);

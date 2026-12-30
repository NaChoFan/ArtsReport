using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArtsReport.Data.Database;

/// <summary>为数据库代理的请求和五种响应提供静态元数据，供禁用反射序列化的宿主使用。</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DatabaseProxyRequest))]
[JsonSerializable(typeof(DatabaseProxyResponse<IReadOnlyList<DatabaseProviderInfo>>), TypeInfoPropertyName = "ProvidersResponse")]
[JsonSerializable(typeof(DatabaseProxyResponse<DatabaseConnectionTestResult>), TypeInfoPropertyName = "ConnectionTestResponse")]
[JsonSerializable(typeof(DatabaseProxyResponse<IReadOnlyList<DatabaseTableInfo>>), TypeInfoPropertyName = "TablesResponse")]
[JsonSerializable(typeof(DatabaseProxyResponse<DatabaseColumnsResponse>), TypeInfoPropertyName = "ColumnsResponse")]
[JsonSerializable(typeof(DatabaseProxyResponse<DatabaseQueryPreviewResult>), TypeInfoPropertyName = "PreviewResponse")]
[JsonSerializable(typeof(DatabaseProxyResponse<object>), TypeInfoPropertyName = "ErrorResponse")]
// 预览行按列名保存装箱值。这里覆盖 DatabaseMetadataService.NormalizePreviewScalar 保留的所有标量。
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(byte))]
[JsonSerializable(typeof(sbyte))]
[JsonSerializable(typeof(short))]
[JsonSerializable(typeof(ushort))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
internal sealed partial class DatabaseProxyJsonContext : JsonSerializerContext
{
}

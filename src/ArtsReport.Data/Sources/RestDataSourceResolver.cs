using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>
/// 提供受宿主授权控制的 REST 接口数据源解析能力，支持参数占位符、请求头与 JSON/XML 响应复用解析。
/// </summary>
public sealed partial class RestDataSourceResolver : IReportDataSourceResolver
{
    private readonly JsonDataSourceResolver _jsonResolver = new();
    private readonly XmlDataSourceResolver _xmlResolver = new();

    /// <inheritdoc />
    public bool CanResolve(ReportDataSource dataSource)
    {
        return dataSource.Kind == ReportDataSourceKind.Rest;
    }

    /// <inheritdoc />
    public async Task<ReportDataTable> ResolveAsync(
        ReportDataSource dataSource,
        ReportDataResolveOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        if (options.SendRestRequest is null && options.HttpClient is null)
        {
            throw new ReportDataSourceException(
                $"REST 数据源 {dataSource.Name} 未配置受宿主授权的请求执行器，请在 ReportDataResolveOptions 中设置 SendRestRequest 或 HttpClient。");
        }

        RestQuerySpec querySpec = ParseQuerySpec(dataSource.Query);
        RestDataRequest request = BuildRequest(dataSource, options, querySpec);

        string payload = options.SendRestRequest is not null
            ? await options.SendRestRequest(request, cancellationToken).ConfigureAwait(false)
            : await SendWithHttpClientAsync(options.HttpClient!, request, dataSource.Name, cancellationToken).ConfigureAwait(false);

        if (payload is null)
        {
            throw new ReportDataSourceException($"REST 数据源 {dataSource.Name} 返回了空响应正文。");
        }

        if (querySpec.Format.Equals("xml", StringComparison.OrdinalIgnoreCase) ||
            (querySpec.Format.Length == 0 && payload.TrimStart().StartsWith('<')))
        {
            return _xmlResolver.ResolveXmlContent(dataSource, payload, querySpec.ExtractPath, cancellationToken);
        }

        return _jsonResolver.ResolveJsonContent(dataSource, payload, querySpec.ExtractPath, cancellationToken);
    }

    private static RestDataRequest BuildRequest(
        ReportDataSource dataSource,
        ReportDataResolveOptions options,
        RestQuerySpec querySpec)
    {
        if (string.IsNullOrWhiteSpace(dataSource.Source))
        {
            throw new ReportDataSourceException($"REST 数据源 {dataSource.Name} 未指定请求地址。");
        }

        string expandedSource = ExpandPlaceholders(dataSource.Source.Trim(), options.Parameters);
        Uri baseOrFullUri = CombineUri(options.RestBaseAddress, expandedSource, dataSource.Name);

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        List<KeyValuePair<string, string>> queryPairs = [];
        string? body = null;

        foreach (ReportDataParameter parameter in dataSource.Parameters)
        {
            if (string.IsNullOrWhiteSpace(parameter.Name)) continue;
            string? valueText = FormatParameterValue(ResolveParameterValue(parameter, options));

            if (parameter.Name.StartsWith("Header:", StringComparison.OrdinalIgnoreCase))
            {
                string headerName = parameter.Name[7..].Trim();
                if (!string.IsNullOrWhiteSpace(headerName) && valueText is not null)
                {
                    headers[headerName] = valueText;
                }
            }
            else if (parameter.Name.Equals("Body", StringComparison.OrdinalIgnoreCase))
            {
                body = valueText;
            }
            else if (valueText is not null)
            {
                queryPairs.Add(new KeyValuePair<string, string>(parameter.Name, valueText));
            }
        }

        Uri finalUri = AppendQueryParameters(baseOrFullUri, queryPairs);
        return new RestDataRequest
        {
            RequestUri = finalUri,
            Method = querySpec.Method,
            Headers = headers,
            Body = body,
            TimeoutSeconds = options.CommandTimeout,
        };
    }

    private static Uri CombineUri(string? baseAddress, string source, string sourceName)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out Uri? absolute))
        {
            ValidateHttpScheme(absolute, sourceName);
            return absolute;
        }

        if (!string.IsNullOrWhiteSpace(baseAddress) &&
            Uri.TryCreate(baseAddress.Trim(), UriKind.Absolute, out Uri? baseUri) &&
            Uri.TryCreate(baseUri, source, out Uri? combined))
        {
            ValidateHttpScheme(combined, sourceName);
            return combined;
        }

        throw new ReportDataSourceException($"REST 数据源 {sourceName} 的请求地址无效：{source}。");
    }

    private static void ValidateHttpScheme(Uri uri, string sourceName)
    {
        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ReportDataSourceException($"REST 数据源 {sourceName} 仅允许 http 或 https 协议。");
        }
    }

    private static string ExpandPlaceholders(string template, ReportParameterBag parameters)
    {
        return PlaceholderRegex().Replace(template, match =>
        {
            string name = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            object? value = parameters.Get(name);
            string text = FormatParameterValue(value) ?? string.Empty;
            return Uri.EscapeDataString(text);
        });
    }

    private static object? ResolveParameterValue(ReportDataParameter parameter, ReportDataResolveOptions options)
    {
        if (!string.IsNullOrWhiteSpace(parameter.Expression))
        {
            if (options.EvaluateParameterExpression is not null)
            {
                return options.EvaluateParameterExpression(parameter.Expression, options.Parameters);
            }

            string expr = parameter.Expression.Trim();
            if (expr.StartsWith("[Parameters.", StringComparison.OrdinalIgnoreCase) && expr.EndsWith(']'))
            {
                string paramName = expr[12..^1].Trim();
                return options.Parameters.Get(paramName);
            }
        }

        if (options.Parameters.TryGet(parameter.Name, out object? bound))
        {
            return bound;
        }

        return parameter.DefaultValue;
    }

    private static string? FormatParameterValue(object? value)
    {
        return value switch
        {
            null => null,
            string text => text,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
    }

    private static Uri AppendQueryParameters(Uri uri, List<KeyValuePair<string, string>> queryPairs)
    {
        if (queryPairs.Count == 0) return uri;

        UriBuilder builder = new(uri);
        StringBuilder query = new(builder.Query.TrimStart('?'));
        foreach (KeyValuePair<string, string> pair in queryPairs)
        {
            if (query.Length > 0) query.Append('&');
            query.Append(Uri.EscapeDataString(pair.Key));
            query.Append('=');
            query.Append(Uri.EscapeDataString(pair.Value));
        }

        builder.Query = query.ToString();
        return builder.Uri;
    }

    private static RestQuerySpec ParseQuerySpec(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new RestQuerySpec("GET", null, string.Empty);
        }

        if (!query.Contains('='))
        {
            return new RestQuerySpec("GET", query.Trim(), string.Empty);
        }

        string method = "GET";
        string? extractPath = null;
        string format = string.Empty;

        string[] parts = query.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
            {
                extractPath = part.Trim();
                continue;
            }

            string key = part[..eq].Trim();
            string value = part[(eq + 1)..].Trim();
            if (key.Equals("method", StringComparison.OrdinalIgnoreCase))
            {
                method = string.IsNullOrWhiteSpace(value) ? "GET" : value.ToUpperInvariant();
            }
            else if (key.Equals("path", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("root", StringComparison.OrdinalIgnoreCase))
            {
                extractPath = value;
            }
            else if (key.Equals("format", StringComparison.OrdinalIgnoreCase))
            {
                format = value;
            }
        }

        return new RestQuerySpec(method, extractPath, format);
    }

    private static async Task<string> SendWithHttpClientAsync(
        HttpClient httpClient,
        RestDataRequest request,
        string sourceName,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage message = new(new HttpMethod(request.Method), request.RequestUri);
        foreach (KeyValuePair<string, string> header in request.Headers)
        {
            if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                message.Content ??= new StringContent(string.Empty, Encoding.UTF8, "application/json");
                message.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        if (request.Body is not null)
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
        }

        using CancellationTokenSource? timeoutCts = request.TimeoutSeconds is > 0
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : null;
        timeoutCts?.CancelAfter(TimeSpan.FromSeconds(request.TimeoutSeconds!.Value));
        CancellationToken effectiveToken = timeoutCts?.Token ?? cancellationToken;

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(message, effectiveToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ReportDataSourceException(
                    $"REST 数据源 {sourceName} 请求失败，HTTP 状态码：{(int)response.StatusCode}。");
            }

            return await response.Content.ReadAsStringAsync(effectiveToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new ReportDataSourceException($"REST 数据源 {sourceName} 网络请求失败。", exception);
        }
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_\.\u4e00-\u9fa5]+)\}|\[Parameters\.([A-Za-z0-9_\.\u4e00-\u9fa5]+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderRegex();

    private sealed record RestQuerySpec(string Method, string? ExtractPath, string Format);
}

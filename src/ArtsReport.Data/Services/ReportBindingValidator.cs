using ArtsReport.Core;

namespace ArtsReport.Data;

/// <summary>校验已物化的直接输入列。保持嵌套路径、计算列和显式 null 的原有语义，不二次枚举业务集合。</summary>
internal static class ReportBindingValidator
{
    /// <summary>在外部查询开始前拒绝未知的严格模式参数，避免错误拼写被模板默认值掩盖。</summary>
    /// <param name="report">当前文档的完整参数定义。</param>
    /// <param name="options">本次运行绑定与校验策略。</param>
    /// <param name="token">枚举字段定义时响应取消。</param>
    internal static void ValidateOptions(ReportDocument report, ReportDataResolveOptions options, CancellationToken token)
    {
        if (!Enum.IsDefined(options.BindingMode)) throw new ArgumentOutOfRangeException(nameof(options.BindingMode));
        foreach (var (name, fields) in options.RequiredFields)
        {
            if (report.FindDataSource(name) is not { Enabled: true } source)
                throw new ReportDataSourceException($"必需字段的数据源 {name} 未声明或未启用。");
            var direct = ReportFieldBindings.Create(source, token).Direct;
            ArgumentNullException.ThrowIfNull(fields);
            foreach (string field in fields)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(field);
                if (!direct.TryGetValue(field, out var definition) || !string.IsNullOrWhiteSpace(definition.Expression))
                    throw new ReportDataSourceException($"数据源 {name} 缺少已启用的直接输入列 {field}。{Suggestion(field, direct.Keys)}");
            }
        }
        if (options.BindingMode != ReportBindingMode.Strict) return;
        var names = ReportParameterTree.Enumerate(report.Parameters).Select(item => item.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in options.Parameters.Names)
        {
            if (!names.Contains(name))
                throw new ReportDataSourceException($"模板未声明参数 {name}。{Suggestion(name, names)}请检查参数名称。");
        }
        foreach (string name in options.InlineJsonSources.Keys.Concat(options.ObjectSources.Keys)
            .Concat(options.InlineCsvSources.Keys).Concat(options.InlineXmlSources.Keys))
        {
            if (report.FindDataSource(name) is null)
                throw new ReportDataSourceException($"模板未声明数据源 {name}。请检查数据源的内部名称。");
        }
    }

    /// <summary>按当前数据源构造一次列清单，首个缺项按一开始的行号定位。无记录的表不推断缺列。</summary>
    /// <param name="report">提供汇总与明细带归属的报表。</param>
    /// <param name="source">解析表对应的数据字典。</param>
    /// <param name="table">当前解析器返回的已物化记录。</param>
    /// <param name="options">本次绑定策略和宿主明确要求的列。</param>
    /// <param name="token">在长表逐行校验时响应取消。</param>
    internal static void ValidateRows(ReportDocument report, ReportDataSource source, ReportDataTable table,
        ReportDataResolveOptions options, CancellationToken token)
    {
        if (table.Rows.Count == 0) return;
        var mode = options.BindingMode;
        options.RequiredFields.TryGetValue(source.Name, out var fields);
        if (fields is null && (mode == ReportBindingMode.Compatible ||
            (mode == ReportBindingMode.Totals && report.Totals.Count == 0))) return;

        var direct = ReportFieldBindings.Create(source, token).Direct;
        HashSet<string> requested = new(fields ?? [], StringComparer.OrdinalIgnoreCase);
        if (mode == ReportBindingMode.Totals) AddTotalInputs(report, source, requested, token);
        string[] required = direct.Values.Where(field => string.IsNullOrWhiteSpace(field.Expression)
            && (mode == ReportBindingMode.Strict || requested.Contains(field.Name)))
            .Select(field => field.Name).ToArray();
        if (required.Length == 0) return;

        for (int index = 0; index < table.Rows.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            ReportDataRow row = table.Rows[index];
            foreach (string name in required)
            {
                if (row.TryGet(name, out _)) continue;
                throw new ReportDataSourceException($"数据源 {source.Name} 第 {index + 1} 行缺少字段 {name}。{Suggestion(name, row.FieldNames)}请检查字段映射。");
            }
        }
    }

    /// <summary>只处理可确定来源的单字段引用。条件表达式、跨表关系和脚本的依赖由执行器决定。</summary>
    /// <param name="report">带有明细带和运行汇总的模板。</param>
    /// <param name="source">待检查的行源。</param>
    /// <param name="requested">合并显式要求和汇总使用的直接字段名。</param>
    /// <param name="token">检查模板中的汇总时响应取消。</param>
    private static void AddTotalInputs(ReportDocument report, ReportDataSource source, HashSet<string> requested, CancellationToken token)
    {
        string prefix = $"[{source.Name}.";
        const string local = "[Fields.";
        HashSet<string>? bands = null;
        foreach (var total in report.Totals)
        {
            token.ThrowIfCancellationRequested();
            if (total.TotalType == ReportTotalKind.Count || !string.IsNullOrWhiteSpace(total.Condition)
                || string.IsNullOrWhiteSpace(total.Expression)) continue;
            string expression = total.Expression.Trim();
            if (!expression.EndsWith(']')) continue;
            if (expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                requested.Add(expression[prefix.Length..^1]);
            if (!expression.StartsWith(local, StringComparison.OrdinalIgnoreCase)) continue;
            bands ??= report.Pages.SelectMany(page => page.Bands).Where(band => band.Kind == ReportBandKind.Data
                && string.Equals(band.DataSourceName, source.Name, StringComparison.OrdinalIgnoreCase))
                .Select(band => band.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(total.EvaluatorBandName) ? bands.Count != 0 : bands.Contains(total.EvaluatorBandName))
                requested.Add(expression[local.Length..^1]);
        }
    }

    /// <summary>仅对短标识符提示相差一次增删或替换的名称，不记录行数据和近似度不明确的候选。</summary>
    /// <param name="expected">需要查找的字段或参数名。</param>
    /// <param name="candidates">当前行列名或模板参数名。</param>
    /// <returns>能明确识别一处拼写差异时给出修复提示。</returns>
    private static string Suggestion(string expected, IEnumerable<string> candidates)
    {
        if (expected.Length is < 3 or > 100) return "";
        string? match = null;
        foreach (string name in candidates)
        {
            if (Math.Abs(expected.Length - name.Length) > 1 || name.Equals(expected, StringComparison.OrdinalIgnoreCase)
                || !name.All(c => char.IsLetterOrDigit(c) || c is '_' or '.')) continue;
            int first = 0;
            while (first < Math.Min(name.Length, expected.Length) &&
                char.ToUpperInvariant(name[first]) == char.ToUpperInvariant(expected[first])) first++;
            if (first == name.Length && first == expected.Length) continue;
            if (!expected.AsSpan(first + (expected.Length >= name.Length ? 1 : 0))
                .Equals(name.AsSpan(first + (name.Length >= expected.Length ? 1 : 0)), StringComparison.OrdinalIgnoreCase)) continue;
            if (match is not null) return "";
            match = name;
        }
        return match is null ? "" : $"发现相近名称 {match}。";
    }
}

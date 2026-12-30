using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout.Tables.ManualBuild;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>将表格向导的行列计划写为可往返的受限构建声明。只改写能逐字还原的向导产物，不运行模板脚本。</summary>
internal static class DynamicTableRules
{
    /// <summary>生成由表名确定的独立方法名，供脚本声明和事件绑定共同使用。</summary>
    /// <param name="name">设计表格名称。</param>
    /// <returns>对应的构建事件处理方法名。</returns>
    internal static string Handler(string name) => name + "_BuildGrid";

    /// <summary>从当前文档重建全部计划，并保证注释、用户脚本和外来声明不会在编辑时被静默覆盖。</summary>
    /// <param name="report">待维护的报表。</param>
    /// <param name="plans">按表名索引的现有计划，未识别时调用方不得使用。</param>
    /// <returns>无脚本或逐字匹配生成器时为真。</returns>
    internal static bool TryRead(ReportDocument report, out Dictionary<string, ManualTablePlan> plans)
    {
        plans = new(StringComparer.Ordinal);
        var bindings = report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).OfType<TableObject>()
            .SelectMany(table => table.ScriptEvents.Where(binding => string.Equals(binding.EventName, "ManualBuild", StringComparison.OrdinalIgnoreCase))
                .Select(binding => (Table: table.Name, Handler: binding.Code))).ToArray();
        if (bindings.Length == 0) return string.IsNullOrWhiteSpace(report.ScriptCode);
        foreach (var binding in bindings)
        {
            if (binding.Handler != Handler(binding.Table)
                || ManualTableParser.Parse(report.ScriptCode, binding.Table, binding.Handler, bindings) is not { } plan
                || !plans.TryAdd(binding.Table, plan)) return false;
        }
        return report.ScriptCode?.ReplaceLineEndings("\n") == Write(plans);
    }

    /// <summary>统一声明包裹多张表，输出顺序独立于画布的层级顺序，便于移动表格后继续编辑。</summary>
    /// <param name="plans">已核对字段、范围和事件的计划。</param>
    /// <returns>完整的受限构建声明。删除最后一张表的规则时返回空文本。</returns>
    internal static string Write(Dictionary<string, ManualTablePlan> plans)
    {
        if (plans.Count == 0) return "";
        StringBuilder text = new("using System;\nusing FastReport.Data;\nusing FastReport.Table;\nnamespace FastReport\n{\n  public class ReportScript\n  {\n");
        foreach (var (table, plan) in plans.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (plan.Counters is not null) text.AppendLine("    public int factor;\n    public int step;");
            text.AppendLine($"    private void {Handler(table)}(object sender, EventArgs e)\n    {{");
            if (plan.Counters is not null)
            {
                AppendProducts(text, table, "step = 0; step < 2", "step", plan.Columns.Count - 1);
                AppendProducts(text, table, $"step = 1; step <= {plan.Rows.Count - 2}", "2", plan.Columns.Count - 1);
            }
            else if (plan.Source is null)
            {
                text.AppendLine($"      int[] columns = new int[] {{ {string.Join(", ", plan.Columns)} }};");
                text.AppendLine($"      int[] rows = new int[] {{ {string.Join(", ", plan.Rows)} }};");
                text.AppendLine($"      foreach (int r in rows)\n      {{\n        {table}.PrintRow(r);");
                text.AppendLine($"        foreach (int c in columns) {{ {table}.PrintColumn(c); }}\n      }}");
            }
            else AppendRecords(text, table, plan);
            text.AppendLine("    }");
        }
        return text.Append("  }\n}").ToString().ReplaceLineEndings("\n");
    }

    /// <summary>在同一列循环下分别输出标题与乘积行，乘数范围只来自受限的正整数输入。</summary>
    /// <param name="text">脚本文本缓冲。</param>
    /// <param name="table">表格名。</param>
    /// <param name="range">由生成器构造的循环起点和终点。</param>
    /// <param name="row">引用的设计行号或循环变量。</param>
    /// <param name="count">乘数列数。</param>
    private static void AppendProducts(StringBuilder text, string table, string range, string row, int count)
    {
        text.AppendLine($"      for ({range}; step++)\n      {{\n        {table}.PrintRow({row});\n        {table}.PrintColumn(0);");
        text.AppendLine($"        for (factor = 1; factor <= {count}; factor++) {{ {table}.PrintColumn(1); }}\n      }}");
    }

    /// <summary>输出明细源初始化、固定头尾与单次记录迭代。主从关系由布局阶段依据字典再次校验。</summary>
    /// <param name="text">脚本文本缓冲。</param>
    /// <param name="table">表格名。</param>
    /// <param name="plan">按行、按列或按字段的声明。</param>
    private static void AppendRecords(StringBuilder text, string table, ManualTablePlan plan)
    {
        string detail = plan.Detail ?? plan.Source!;
        string? master = plan.Detail is null ? plan.Parent : plan.Source;
        if (master is not null) text.AppendLine($"      DataSourceBase master = Report.GetDataSource(\"{master}\");");
        text.AppendLine($"      DataSourceBase records = Report.GetDataSource(\"{detail}\");");
        if (plan.Detail is not null)
        {
            text.AppendLine("      master.Init();\n      while (master.HasMoreRows)\n      {");
            foreach (int row in plan.Prefix) text.AppendLine($"        {table}.PrintRow({row}); {table}.PrintColumns();");
        }
        text.AppendLine(master is null ? "      records.Init();" : "      records.Init(master);");
        if (plan.FieldCells is { } fields)
        {
            text.AppendLine("      int count = records.Columns.Count;");
            text.AppendLine($"      {table}.PrintRow(0);\n      for (int i = 0; i < count; i++)\n      {{");
            text.AppendLine($"        {fields.Header}.Text = records.Columns[i].Alias;\n        {table}.PrintColumn(0);\n      }}");
            text.AppendLine($"      while (records.HasMoreRows)\n      {{\n        {table}.PrintRow(1);");
            text.AppendLine($"        for (int i = 0; i < count; i++)\n        {{\n          {fields.Body}.Text = records[records.Columns[i]].ToString();");
            text.AppendLine($"          {table}.PrintColumn(0);\n        }}\n        records.Next();\n      }}");
            if (plan.FitToPage)
            {
                text.AppendLine($"      {table}.ResultTable.AfterCalcBounds += new EventHandler({table}_Fit);\n    }}");
                text.AppendLine($"    private void {table}_Fit(object sender, EventArgs e)\n    {{");
                text.AppendLine("      TableResult grid = sender as TableResult;\n      float width = grid.Width;\n      float page = Engine.PageWidth;");
                text.AppendLine("      if (width > page)\n      {\n        float ratio = page / width;\n        foreach (TableColumn col in grid.Columns)");
                text.AppendLine("        {\n          col.AutoSize = false;\n          col.Width *= ratio;\n        }\n        grid.CalcHeight();\n      }");
            }
            return;
        }

        string pair = plan.ByColumn ? $"{table}.PrintColumn({{0}}); {table}.PrintRows();" : $"{table}.PrintRow({{0}}); {table}.PrintColumns();";
        foreach (int index in plan.Detail is null ? plan.Prefix : plan.DetailHeaders) text.AppendLine("      " + string.Format(pair, index));
        text.AppendLine("      while (records.HasMoreRows)\n      {");
        if (plan.Break is { } condition)
            text.AppendLine($"        if (((String)Report.GetColumnValue(\"{detail}.{condition.Field}\")) == \"{condition.Value}\") {{ {table}.PageBreak(); }}");
        text.AppendLine("        " + string.Format(pair, plan.Body));
        text.AppendLine("        records.Next();\n      }");
        foreach (int index in plan.Suffix) text.AppendLine("      " + string.Format(pair, index));
        if (plan.Detail is not null) text.AppendLine("        master.Next();\n      }");
    }
}

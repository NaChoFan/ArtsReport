using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>提供页面内报表带布局计划构建能力。</summary>
internal sealed class BandLayoutPlanner
{
    /// <summary>构建指定页面的报表带布局计划。</summary>
    public List<BandLayoutPlan> CreatePlans(ReportPage page, ReportExecutionContext context, IReadOnlyList<ReportDataRelation> relations, ContinuationCursor? continuation = null)
    {
        List<BandLayoutPlan> plans = [];
        AddSingleBands(plans, page, ReportBandKind.ReportTitle);
        AddSingleBands(plans, page, ReportBandKind.PageHeader);
        List<ReportDataRow> reportRows = AddDataBandsWithGroups(plans, page, context, relations, continuation);
        foreach (ReportBand summary in page.Bands.Where(band => band.Kind == ReportBandKind.ReportSummary))
        {
            plans.Add(new BandLayoutPlan { Band = summary, AggregateRows = reportRows.ToArray() });
        }
        return plans;
    }

    private static void AddSingleBands(List<BandLayoutPlan> plans, ReportPage page, ReportBandKind kind)
    {
        foreach (ReportBand band in page.Bands.Where(band => band.Kind == kind))
        {
            plans.Add(new BandLayoutPlan { Band = band });
        }
    }

    private static List<ReportDataRow> AddDataBandsWithGroups(List<BandLayoutPlan> plans, ReportPage page, ReportExecutionContext context, IReadOnlyList<ReportDataRelation> relations, ContinuationCursor? continuation)
    {
        List<ReportDataRow> reportRows = [];
        List<ReportBand> headers = page.Bands.Where(band => band.Kind == ReportBandKind.GroupHeader).ToList();
        List<ReportBand?> footers = ResolveFooters(headers, page.Bands.Where(band => band.Kind == ReportBandKind.GroupFooter).ToList());
        Dictionary<ReportDataRelation, ReportDataRelationIndex> relationIndexes = [];
        List<ReportBand> dataHeaders = page.Bands.Where(band => band.Kind == ReportBandKind.DataHeader).ToList();
        List<ReportBand> dataFooters = page.Bands.Where(band => band.Kind == ReportBandKind.DataFooter).ToList();
        List<ReportBand> rootDataBands = GetRootDataBands(page).ToList();
        for (int rootIndex = 0; rootIndex < rootDataBands.Count; rootIndex++)
        {
            ReportBand dataBand = rootDataBands[rootIndex];
            int firstRootPlan = plans.Count;
            List<ReportBand> matchedDataHeaders = MatchDataAttachedBands(dataHeaders, dataBand, rootIndex == 0);
            List<ReportBand> matchedDataFooters = MatchDataAttachedBands(dataFooters, dataBand, rootIndex == 0);
            if (string.IsNullOrWhiteSpace(dataBand.DataSourceName))
            {
                int rowCount = dataBand.RowCount > 0 ? dataBand.RowCount : 1;
                rowCount -= continuation?.Consume(rowCount) ?? 0;
                if (rowCount == 0) continue;
                AddDataHeaders(plans, matchedDataHeaders, dataBand, null);
                bool enableVirtualColumns = CanUseColumns(page, dataBand);
                bool hasVirtualChildren = page.Bands.Any(band => ReportBandExpressionReferences.IsChildOf(band, dataBand));
                List<BandLayoutPlan>? virtualBlock = enableVirtualColumns ? null : [];
                for (int rowIndex = 0; rowIndex < rowCount; rowIndex++)
                {
                    ReportDataRow virtualRow = new();
                    List<BandLayoutPlan> block = virtualBlock ?? [];
                    block.Add(new BandLayoutPlan { Band = dataBand, DataRow = virtualRow });
                    if (hasVirtualChildren) AddChildBandPlans(block, page, dataBand, virtualRow);
                    AddColumnBlock(plans, block, dataBand, rowIndex, rowIndex == rowCount - 1, enableVirtualColumns);
                    virtualBlock?.Clear();
                }
                foreach (ReportBand dataFooter in matchedDataFooters)
                {
                    plans.Add(new BandLayoutPlan { Band = dataFooter, RowOwnerBand = dataBand });
                }
                continue;
            }
            if (!context.TryGetTable(dataBand.DataSourceName, out ReportDataTable? table) || table is null)
            {
                if (continuation is not null) continue;
                AddDataHeaders(plans, matchedDataHeaders, dataBand, null);
                plans.Add(new BandLayoutPlan { Band = dataBand });
                AddChildBandPlans(plans, page, dataBand, null);
                foreach (ReportBand dataFooter in matchedDataFooters)
                {
                    plans.Add(new BandLayoutPlan { Band = dataFooter, RowOwnerBand = dataBand });
                }
                continue;
            }

            object?[] previousValues = new object?[headers.Count];
            object?[] values = new object?[headers.Count];
            ReportDataRow? previousRow = null;
            List<List<ReportDataRow>> groupRows = headers.Select(_ => new List<ReportDataRow>()).ToList();
            BandLayoutPlan?[] activeHeaderPlans = new BandLayoutPlan?[headers.Count];
            bool firstRow = true;
            int columnRowIndex = 0;
            List<ReportDataRow> processedRows = BandRowProcessor.Process(dataBand, table.Rows, context).ToList();
            if (continuation is not null)
            {
                // 屏幕上的顺序已含筛选和排序。先剔除旧记录，再生成分组、子带和汇总，避免打印旧记录的小计。
                processedRows.RemoveRange(0, continuation.Consume(processedRows.Count));
                if (processedRows.Count == 0) continue;
            }
            // 嵌在分组数据带里的表头属于本组。页面级独立表头仍只输出一次，空表沿用原来的空行上下文。
            var groupDataHeaders = headers.Count > 0 && processedRows.Count > 0
                ? matchedDataHeaders.Where(header => !string.IsNullOrWhiteSpace(header.ParentBandName)).ToArray()
                : [];
            var outerDataHeaders = matchedDataHeaders.Except(groupDataHeaders).ToArray();
            AddDataHeaders(plans, outerDataHeaders, dataBand, processedRows.FirstOrDefault());
            bool enableColumns = CanUseColumns(page, dataBand);
            ReportBand[] repeatingHeaders = outerDataHeaders.Concat(headers).Concat(groupDataHeaders)
                .Where(header => header.RepeatOnEveryPage).ToArray();
            // 普通平铺数据在筛选和排序完成后不再执行取值回调。分组或明细取值可能改变后续行的归属，
            // 此时仍逐行读取当前页的带关系，避免把某一行的判断缓存到后续行或下一遍分页。
            bool inspectDetails = headers.Count > 0 || page.Bands.Any(band => IsDetailOf(band, dataBand));
            bool inspectChildren = inspectDetails || page.Bands.Any(band => ReportBandExpressionReferences.IsChildOf(band, dataBand));
            // 多栏布局在首计划上保留整个列块用于测量，只有单栏的临时列表可以跨行复用。
            List<BandLayoutPlan>? singleColumnBlock = enableColumns ? null : [];
            for (int rowIndex = 0; rowIndex < processedRows.Count; rowIndex++)
            {
                ReportDataRow row = processedRows[rowIndex];
                BandLayoutPlan dataPlan = new() { Band = dataBand, DataRow = row };
                dataPlan.RepeatGroupHeaders = repeatingHeaders;
                List<BandLayoutPlan> block = singleColumnBlock ?? [];
                block.Add(dataPlan);
                if (inspectChildren) AddChildBandPlans(block, page, dataBand, row);
                // 整单汇总按主行、递归明细的顺序追加。普通子带复用父行，不单独参与汇总。
                reportRows.Add(row);
                if (inspectDetails) AddDetailBands(block, page, context, relations, relationIndexes, dataBand, row, reportRows);
                // 从带自然换页也处于根分组内；组头需要根行与根源，不能借用触发换页的明细行。
                // 保存在本条根记录的计划块上，不回写共享Band，也不改变明细自己的取数/关系上下文。
                if (dataPlan.RepeatGroupHeaders.Count > 0)
                    for (int index = 1; index < block.Count; index++)
                    {
                        BandLayoutPlan descendant = block[index];
                        descendant.RepeatGroupHeaders = dataPlan.RepeatGroupHeaders;
                        descendant.RepeatGroupHeaderContext = dataPlan;
                    }
                if (dataBand.KeepDetail && block.Count > 1)
                {
                    // KeepDetail 只挂在主计划上；后续明细仍逐带正常布局，整块超过单页时允许自然拆分。
                    BandLayoutPlan[] following = new BandLayoutPlan[block.Count - 1];
                    block.CopyTo(1, following, 0, following.Length);
                    dataPlan.KeepWithNextHeight = following.Sum(item => item.Band.Height);
                    dataPlan.KeepWithNextPlans = following;
                }

                for (int level = 0; level < headers.Count; level++)
                    values[level] = GetGroupValue(row, headers[level].GroupExpression, context, dataBand.DataSourceName);
                int changedLevel = firstRow ? 0 : FindChangedLevel(previousValues, values);
                if (!firstRow && changedLevel < headers.Count)
                {
                    AddClosingFooters(plans, headers, footers, groupRows, activeHeaderPlans, changedLevel, previousRow);
                }

                if (changedLevel < headers.Count)
                {
                    // 每个新分组都从第一栏重新开始；组头保持整页宽度，随后列流独立计算。
                    columnRowIndex = 0;
                    for (int level = changedLevel; level < groupRows.Count; level++)
                    {
                        groupRows[level].Clear();
                    }
                    AddOpeningHeaders(plans, headers, activeHeaderPlans, changedLevel, row,
                        groupDataHeaders.Sum(header => header.Height) + block.Sum(item => item.Band.Height));
                    AddDataHeaders(plans, groupDataHeaders, dataBand, row);
                }

                foreach (List<ReportDataRow> rows in groupRows)
                {
                    rows.Add(row);
                }

                AddColumnBlock(plans, block, dataBand, columnRowIndex, rowIndex == processedRows.Count - 1, enableColumns);
                singleColumnBlock?.Clear();
                columnRowIndex++;
                (previousValues, values) = (values, previousValues);
                previousRow = row;
                firstRow = false;
            }

            if (!firstRow)
            {
                AddClosingFooters(plans, headers, footers, groupRows, activeHeaderPlans, 0, previousRow);
            }
            else if (dataBand.PrintIfDataSourceEmpty)
            {
                // FastReport 的 PrintIfDatasourceEmpty 会为零记录数据源保留一次带输出，字段表达式自然求值为空。
                List<BandLayoutPlan> block = [new BandLayoutPlan { Band = dataBand, DataRow = new ReportDataRow() }];
                AddChildBandPlans(block, page, dataBand, block[0].DataRow);
                AddColumnBlock(plans, block, dataBand, 0, true, CanUseColumns(page, dataBand));
            }
            foreach (ReportBand dataFooter in matchedDataFooters)
            {
                plans.Add(new BandLayoutPlan
                {
                    Band = dataFooter,
                    DataRow = previousRow,
                    AggregateRows = processedRows.ToArray(),
                    RowOwnerBand = dataBand,
                });
            }
            // 同一组带可参与多个根数据带的分组，归属必须保存在各次计划上，不能回写共享Band源名。
            // 只扫描当前根新增的计划，不逐记录回查全报表；KeepTogether等计划引用也随同获得正确归属。
            for (int index = firstRootPlan; index < plans.Count; index++)
                if (plans[index].Band.Kind is ReportBandKind.GroupHeader or ReportBandKind.GroupFooter)
                    plans[index].RowOwnerBand = dataBand;
        }

        return reportRows;
    }

    /// <summary>按数据带本次实际遍历的首行生成表头计划，不把行状态写回共享带。</summary>
    /// <param name="plans">按输出顺序追加的计划列表。</param>
    /// <param name="headers">当前数据带或分组匹配的表头。</param>
    /// <param name="owner">提供行及字段归属的数据带。</param>
    /// <param name="firstRow">排序筛选后的首行，空表或虚拟带为空。</param>
    private static void AddDataHeaders(List<BandLayoutPlan> plans, IEnumerable<ReportBand> headers, ReportBand owner, ReportDataRow? firstRow)
    {
        foreach (var header in headers)
            plans.Add(new BandLayoutPlan { Band = header, RowOwnerBand = owner, DataRow = firstRow });
    }

    private static List<ReportBand> MatchDataAttachedBands(List<ReportBand> candidates, ReportBand dataBand, bool isFirstRoot)
    {
        return candidates
            .Where(band => (!string.IsNullOrWhiteSpace(band.ParentBandName) && string.Equals(band.ParentBandName, dataBand.Name, StringComparison.OrdinalIgnoreCase))
                || (isFirstRoot && string.IsNullOrWhiteSpace(band.ParentBandName)))
            .ToList();
    }

    /// <summary>判断顶级 DataBand 是否能把每条主记录及其递归从记录作为连续列块安全布局。</summary>
    private static bool CanUseColumns(ReportPage page, ReportBand dataBand)
    {
        return dataBand.ColumnCount > 1
            && page.Bands.Contains(dataBand);
    }

    /// <summary>把一条主记录及其递归从记录标记为不可拆的列块，并追加到总计划。</summary>
    private static void AddColumnBlock(List<BandLayoutPlan> plans, List<BandLayoutPlan> block, ReportBand ownerBand, int rowIndex, bool isSequenceEnd, bool enableColumns)
    {
        int count = enableColumns ? Math.Max(1, ownerBand.ColumnCount) : 1;
        DataBandColumnLayout layout = enableColumns ? ownerBand.ColumnLayout : DataBandColumnLayout.AcrossThenDown;
        int columnIndex = layout == DataBandColumnLayout.AcrossThenDown ? rowIndex % count : 0;
        double estimatedHeight = enableColumns ? block.Sum(plan => plan.Band.Height) : 0;
        for (int index = 0; index < block.Count; index++)
        {
            BandLayoutPlan plan = block[index];
            plan.ColumnIndex = columnIndex;
            plan.ColumnCount = count;
            plan.ColumnWidth = ownerBand.ColumnWidth;
            plan.ColumnLayout = layout;
            plan.ColumnOwnerBand = enableColumns ? ownerBand : null;
            plan.IsColumnBlockStart = enableColumns && index == 0;
            plan.IsColumnBlockEnd = enableColumns && index == block.Count - 1;
            plan.ColumnBlockEstimatedHeight = estimatedHeight;
            plan.IsColumnRowEnd = !enableColumns || (index == block.Count - 1 && (layout != DataBandColumnLayout.AcrossThenDown || columnIndex == count - 1 || isSequenceEnd));
            plan.IsColumnSequenceEnd = !enableColumns || (index == block.Count - 1 && isSequenceEnd);
        }
        if (enableColumns && block.Count > 0) block[0].ColumnBlockPlans = block;
        plans.AddRange(block);
    }

    /// <summary>
    /// 把 FastReport ChildBand 作为父带记录块的一部分递归追加，并复用父带当前数据行。
    /// ChildBand 不独立取数，因此不能进入普通主从 DataBand 的关系解析路径。
    /// </summary>
    private static void AddChildBandPlans(ICollection<BandLayoutPlan> plans, ReportPage page, ReportBand parentBand, ReportDataRow? row)
    {
        HashSet<string>? ancestry = null;
        AppendChildren(parentBand);

        // 递归子带共享根父记录与源归属；不在每条记录中反查整个计划列表，也不读取其他表。
        void AppendChildren(ReportBand parent)
        {
            foreach (ReportBand child in page.Bands)
            {
                if (!ReportBandExpressionReferences.IsChildOf(child, parent)) continue;
                ancestry ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase) { parentBand.Name };
                if (!ancestry.Add(child.Name)) continue;
                plans.Add(new BandLayoutPlan { Band = child, DataRow = row, RowOwnerBand = parentBand });
                AppendChildren(child);
                ancestry.Remove(child.Name);
            }
        }
    }

    /// <summary>按带名匹配直接从带，保留原有的大小写不敏感比较和空值规则。</summary>
    private static bool IsDetailOf(ReportBand band, ReportBand parent) =>
        band.Kind == ReportBandKind.Data && string.Equals(band.ParentBandName, parent.Name, StringComparison.OrdinalIgnoreCase);

    private static void AddDetailBands(
        List<BandLayoutPlan> plans,
        ReportPage page,
        ReportExecutionContext context,
        IReadOnlyList<ReportDataRelation> relations,
        Dictionary<ReportDataRelation, ReportDataRelationIndex> relationIndexes,
        ReportBand parentBand,
        ReportDataRow parentRow,
        List<ReportDataRow> reportRows,
        HashSet<string>? ancestry = null)
    {
        foreach (ReportBand detailBand in page.Bands)
        {
            if (!IsDetailOf(detailBand, parentBand)) continue;
            // 名称循环会导致无限嵌套；检测到循环时忽略该支路，其他数据带仍可正常布局。
            ancestry ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase) { parentBand.Name };
            if (!ancestry.Add(detailBand.Name)) continue;
            try
            {
                if (string.IsNullOrWhiteSpace(detailBand.DataSourceName))
                {
                    for (int rowIndex = 0; rowIndex < detailBand.RowCount; rowIndex++) plans.Add(new BandLayoutPlan { Band = detailBand, DataRow = new ReportDataRow() });
                    continue;
                }
                if (!context.TryGetTable(detailBand.DataSourceName, out ReportDataTable? table) || table is null)
                {
                    continue;
                }
                IEnumerable<ReportDataRow> relatedRows = ResolveDetailRows(parentBand, detailBand, parentRow, table, relations, relationIndexes);
                List<ReportDataRow> processedRows = BandRowProcessor.Process(detailBand, relatedRows, context).ToList();
                if (processedRows.Count == 0 && detailBand.PrintIfDataSourceEmpty)
                {
                    plans.Add(new BandLayoutPlan { Band = detailBand, DataRow = new ReportDataRow() });
                }
                foreach (ReportDataRow detailRow in processedRows)
                {
                    plans.Add(new BandLayoutPlan { Band = detailBand, DataRow = detailRow });
                    AddChildBandPlans(plans, page, detailBand, detailRow);
                    reportRows.Add(detailRow);
                    AddDetailBands(plans, page, context, relations, relationIndexes, detailBand, detailRow, reportRows, ancestry);
                }
            }
            finally
            {
                ancestry.Remove(detailBand.Name);
            }
        }
    }

    /// <summary>优先使用 Band 显式键；未配置时消费报表 Dictionary 中启用的主从关系。</summary>
    private static IEnumerable<ReportDataRow> ResolveDetailRows(
        ReportBand parentBand,
        ReportBand detailBand,
        ReportDataRow parentRow,
        ReportDataTable detailTable,
        IReadOnlyList<ReportDataRelation> relations,
        Dictionary<ReportDataRelation, ReportDataRelationIndex> relationIndexes)
    {
        if (!string.IsNullOrWhiteSpace(detailBand.ParentKeyExpression) || !string.IsNullOrWhiteSpace(detailBand.DetailKeyExpression))
        {
            // 任意一侧声明了显式键就必须两侧完整；缺列不能退回Dictionary或把null当作缺省键匹配。
            if (string.IsNullOrWhiteSpace(detailBand.ParentKeyExpression) || string.IsNullOrWhiteSpace(detailBand.DetailKeyExpression)
                || !TryGetFieldValue(parentRow, detailBand.ParentKeyExpression, parentBand.DataSourceName, out object? parentKey)) return [];
            return detailTable.Rows.Where(row => TryGetFieldValue(row, detailBand.DetailKeyExpression, detailBand.DataSourceName, out object? detailKey) && RelationEquals(parentKey, detailKey));
        }

        ReportDataRelation[] candidates = relations.Where(item =>
            (string.IsNullOrWhiteSpace(detailBand.RelationName) || string.Equals(item.Name, detailBand.RelationName, StringComparison.OrdinalIgnoreCase))
            && string.Equals(item.ParentDataSourceName, parentBand.DataSourceName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.ChildDataSourceName, detailBand.DataSourceName, StringComparison.OrdinalIgnoreCase)).ToArray();
        ReportDataRelation? relation = candidates.FirstOrDefault(item => item.Enabled);
        // 从未声明关联的历史独立子表可重复全部行；已声明但禁用的关系绝不能被当成独立子表。
        if (relation is null) return string.IsNullOrWhiteSpace(detailBand.RelationName) && candidates.Length == 0 ? detailTable.Rows : [];
        if (!relationIndexes.TryGetValue(relation, out ReportDataRelationIndex? index))
        {
            index = new ReportDataRelationIndex(relation, detailTable);
            relationIndexes[relation] = index;
        }
        return index.FindChildren(parentRow);
    }
    /// <summary>显式键只接受既有字段引用语法，区分缺失字段与显式空值，不执行任意表达式。</summary>
    /// <param name="row">参与主从匹配的一侧数据行。</param>
    /// <param name="expression">该侧配置的单字段键。</param>
    /// <param name="sourceName">该侧所属数据带的内部源名，不使用另一侧的名称。</param>
    /// <param name="value">字段实际值，允许显式空值。</param>
    /// <returns>仅已声明且实际存在于行中的字段返回真。</returns>
    private static bool TryGetFieldValue(ReportDataRow row, string? expression, string? sourceName, out object? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(expression)) return false;
        return row.TryGet(BandRowProcessor.NormalizeField(expression, sourceName), out value);
    }

    private static bool RelationEquals(object? parent, object? detail)
    {
        if (parent is null || detail is null) return parent is null && detail is null;
        if (Equals(parent, detail)) return true;
        return string.Equals(Convert.ToString(parent, System.Globalization.CultureInfo.InvariantCulture), Convert.ToString(detail, System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }
    private static int FindChangedLevel(object?[] previous, object?[] current)
    {
        for (int index = 0; index < current.Length; index++)
        {
            if (!Equals(previous[index], current[index]))
            {
                return index;
            }
        }

        return current.Length;
    }

    private static void AddOpeningHeaders(
        List<BandLayoutPlan> plans,
        List<ReportBand> headers,
        BandLayoutPlan?[] activeHeaderPlans,
        int start,
        ReportDataRow row,
        double dataHeight)
    {
        for (int index = start; index < headers.Count; index++)
        {
            ReportBand header = headers[index];
            // KeepWithData 只保证组头和首条数据；KeepTogether 在组关闭、成员完整后回填整个动态组块。
            double followingHeight = header.KeepWithData
                ? headers.Skip(index + 1).Sum(item => item.Height) + dataHeight
                : 0;
            BandLayoutPlan headerPlan = new()
            {
                Band = header,
                DataRow = row,
                KeepWithNextHeight = followingHeight,
                // 内层组头自己换页时需要先重复仍处于活动状态的外层组头。
                RepeatGroupHeaders = headers.Take(index).Where(item => item.RepeatOnEveryPage).ToArray(),
                // 同名组头已经出现过，说明当前不是第一个分组，此时才允许强制换页。
                ForcePageBreakBefore = header.StartNewPage && plans.Any(plan => ReferenceEquals(plan.Band, header)),
            };
            plans.Add(headerPlan);
            activeHeaderPlans[index] = headerPlan;
        }
    }

    private static List<ReportBand?> ResolveFooters(IReadOnlyList<ReportBand> headers, IReadOnlyList<ReportBand> footers)
    {
        List<ReportBand?> result = [];
        HashSet<ReportBand> assigned = [];
        for (int index = 0; index < headers.Count; index++)
        {
            ReportBand? footer = footers.FirstOrDefault(item =>
                !assigned.Contains(item) &&
                string.Equals(item.GroupHeaderName, headers[index].Name, StringComparison.OrdinalIgnoreCase));
            footer ??= index < footers.Count && !assigned.Contains(footers[index]) ? footers[index] : null;
            result.Add(footer);
            if (footer is not null)
            {
                assigned.Add(footer);
            }
        }

        return result;
    }

    private static void AddClosingFooters(
        List<BandLayoutPlan> plans,
        IReadOnlyList<ReportBand> headers,
        IReadOnlyList<ReportBand?> footers,
        IReadOnlyList<List<ReportDataRow>> groupRows,
        BandLayoutPlan?[] activeHeaderPlans,
        int start,
        ReportDataRow? row)
    {
        for (int index = footers.Count - 1; index >= start; index--)
        {
            if (footers[index] is ReportBand footer)
            {
                BandLayoutPlan footerPlan = new()
                {
                    Band = footer,
                    DataRow = row,
                    AggregateRows = groupRows[index].ToArray(),
                    // 组尾落到新页时仍属于当前分组，应重复当前层及全部活动外层组头。
                    RepeatGroupHeaders = headers.Take(index + 1).Where(item => item.RepeatOnEveryPage).ToArray(),
                };
                plans.Add(footerPlan);
                if (footer.KeepWithData)
                {
                    AttachFooterToLastDataPlan(plans);
                }
            }

            CompleteKeepTogetherGroup(plans, headers[index], activeHeaderPlans[index]);
            activeHeaderPlans[index] = null;
        }
    }

    /// <summary>把刚输出的组尾及它与最后一条数据之间的嵌套组尾合并到同一个预分页块。</summary>
    private static void AttachFooterToLastDataPlan(List<BandLayoutPlan> plans)
    {
        int dataIndex = plans.FindLastIndex(plan => plan.Band.Kind == ReportBandKind.Data);
        if (dataIndex < 0) return;
        BandLayoutPlan dataPlan = plans[dataIndex];
        BandLayoutPlan[] keepPlans = (dataPlan.KeepWithNextPlans ?? [])
            .Concat(plans.Skip(dataIndex + 1))
            .Distinct()
            .ToArray();
        dataPlan.KeepWithNextPlans = keepPlans;
        dataPlan.KeepWithNextHeight = keepPlans.Sum(plan => plan.Band.Height);
    }

    /// <summary>在分组成员全部已知后，把组头之后直到对应组尾的所有计划回填为完整 KeepTogether 块。</summary>
    private static void CompleteKeepTogetherGroup(List<BandLayoutPlan> plans, ReportBand header, BandLayoutPlan? headerPlan)
    {
        if (!header.KeepTogether || headerPlan is null) return;
        int headerIndex = plans.IndexOf(headerPlan);
        if (headerIndex < 0) return;
        BandLayoutPlan[] groupPlans = plans.Skip(headerIndex + 1).ToArray();
        headerPlan.KeepWithNextPlans = groupPlans;
        headerPlan.KeepWithNextHeight = groupPlans.Sum(plan => plan.Band.Height);
    }

    /// <summary>运行规划和设计期分组上下文共用根数据带选择；虚拟行分支仍由调用方处理。</summary>
    internal static IEnumerable<ReportBand> GetRootDataBands(ReportPage page) => page.Bands
        .Where(band => band.Kind == ReportBandKind.Data && string.IsNullOrWhiteSpace(band.ParentBandName));

    private static object? GetGroupValue(ReportDataRow row, string? expression, ReportExecutionContext context, string? dataSourceName)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return null;
        }

        string field = BandRowProcessor.NormalizeField(expression, dataSourceName);

        ReportDataRow? previousRow = context.CurrentRow;
        string? previousDataSourceName = context.CurrentDataSourceName;
        try
        {
            context.CurrentRow = row;
            context.CurrentDataSourceName = dataSourceName;
            return context.GetCurrentFieldValue(field);
        }
        finally
        {
            context.CurrentRow = previousRow;
            context.CurrentDataSourceName = previousDataSourceName;
        }
    }
}

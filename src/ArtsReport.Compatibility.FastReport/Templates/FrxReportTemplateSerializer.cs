using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

/// <summary>
/// 提供 FastReport FRX 模板基础读取能力。
/// </summary>
public sealed partial class FrxReportTemplateSerializer : IReportTemplateSerializer
{
    private static readonly HashSet<string> KnownConnectionAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Name", "Alias", "Enabled", "ReferenceName", "Provider", "ConnectionString", "ConnectionStringExpression", "LoginPrompt", "CommandTimeout", "CanContainProcedures",
    };
    private static readonly HashSet<string> KnownChartSeriesAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Name", "LegendText", "Title", "SeriesType", "ChartType", "DataSource", "CategoryExpression", "Label", "Argument",
        "ArgumentColumn", "XValue", "XValue1", "ValueExpression", "Value", "ValueColumn", "YValue", "YValue1", "DataColumn",
        "Color", "BorderColor", "MarkerStyle",
    };
    /// <inheritdoc />
    public TemplateFormat Format => TemplateFormat.Frx;

    /// <summary>仅设计器服务启用。显式表名按原义保留，旧 Fields 引用在数据带和字典全部映射后再补全。</summary>
    internal bool UseQualifiedFieldNames { get; init; }

    /// <inheritdoc />
    public bool CanRead(Stream stream, string? fileName = null)
    {
        TemplateFormat format = TemplateFormatDetector.DetectByFileName(fileName);
        return format == TemplateFormat.Frx || format == TemplateFormat.Auto && TemplateFormatDetector.DetectByContent(stream) == TemplateFormat.Frx;
    }

    /// <inheritdoc />
    public async Task<ReportDocument> ReadAsync(Stream stream, ReportLoadOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true, CloseInput = false, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            });
            XDocument document = await XDocument.LoadAsync(reader, LoadOptions.SetLineInfo, cancellationToken).ConfigureAwait(false);
            // 限定名策略跟随本次 XML 树，不借用全局开关，常规宿主并行加载时仍使用原有模型。
            if (UseQualifiedFieldNames) document.AddAnnotation(this);
            var report = MapReport(document, options, cancellationToken);
            if (UseQualifiedFieldNames) QualifyDesignerFields(report);
            return report;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not ReportTemplateSerializationException)
        {
            throw new ReportTemplateSerializationException("FRX 模板格式无效，无法读取报表。", exception);
        }
    }

    /// <inheritdoc />
    public async Task WriteAsync(ReportDocument report, Stream stream, ReportSaveOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            _ = ReportParameterTree.Enumerate(report.Parameters);
            XDocument document = new(new XDeclaration("1.0", "utf-8", null), MapReportElement(report));
            await document.SaveAsync(stream, SaveOptions.None, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not ReportTemplateSerializationException)
        {
            throw new ReportTemplateSerializationException("写出 FRX 模板失败。", exception);
        }
    }

    private static XElement MapReportElement(ReportDocument report)
    {
        XElement root = new("Report",
            new XAttribute("ReportInfo.Name", report.Name),
            OptionalAttribute("ReportInfo.Author", report.Author),
            OptionalAttribute("PrintSettings.CopyNames", report.PrintCopyNames),
            OptionalAttribute("ReportInfo.Description", report.Description),
            OptionalAttribute("ReportInfo.Keywords", report.Keywords),
            OptionalAttribute("ReportInfo.CreatorVersion", report.Creator));
        if (report.DefaultPrinterName is { } printer)
        {
            root.Add(new XAttribute("PrintSettings.SavePrinterWithReport", true));
            root.Add(new XAttribute("PrintSettings.Printer", printer));
        }
        if (!string.IsNullOrWhiteSpace(report.ScriptCode)) root.Add(new XElement("ScriptText", report.ScriptCode));
        AddAttribute(root, "StartReportEvent", report.StartReportEvent);
        if (report.MaxPages > 0) root.Add(new XAttribute("MaxPages", report.MaxPages));
        if (report.DoublePass) root.Add(new XAttribute("DoublePass", true));
        AddAttribute(root, "FinishReportEvent", report.FinishReportEvent);
        if (report.ReferencedAssemblies.Count > 0)
        {
            // FRX数组使用CRLF分隔，不按逗号拆分（程序集完整名称自身包含逗号）。
            if (report.ReferencedAssemblies.Any(name => name is null || name.IndexOfAny(['\r', '\n', '\0']) >= 0))
                throw new InvalidOperationException("FRX程序集引用项不能包含换行、空字符或null。");
            root.SetAttributeValue("ReferencedAssemblies", string.Join("\r\n", report.ReferencedAssemblies));
        }

        XElement dictionary = new("Dictionary");
        Dictionary<string, XElement> connectionElements = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataConnection connection in report.DataConnections)
        {
            string provider = IsValidXmlElementName(connection.Provider) ? connection.Provider : "DataConnectionBase";
            XElement connectionElement = new(provider, new XAttribute("Name", connection.Name));
            AddAttribute(connectionElement, "Alias", connection.Alias);
            if (!connection.Enabled) connectionElement.SetAttributeValue("Enabled", false);
            AddAttribute(connectionElement, "ReferenceName", connection.ReferenceName);
            AddAttribute(connectionElement, "ConnectionString", connection.ConnectionString);
            AddAttribute(connectionElement, "ConnectionStringExpression", ToFrxExpression(connection.ConnectionStringExpression));
            if (connection.LoginPrompt.HasValue) connectionElement.SetAttributeValue("LoginPrompt", connection.LoginPrompt.Value);
            if (connection.CommandTimeout.HasValue) connectionElement.SetAttributeValue("CommandTimeout", connection.CommandTimeout.Value.ToString(CultureInfo.InvariantCulture));
            if (connection.CanContainProcedures.HasValue) connectionElement.SetAttributeValue("CanContainProcedures", connection.CanContainProcedures.Value);
            foreach ((string name, string value) in connection.ProviderOptions.OrderBy(option => option.Key, StringComparer.Ordinal))
            {
                // 已识别属性由强类型字段写出；扩展包只负责未知 Provider 属性，避免产生重复 XML Attribute。
                if (!KnownConnectionAttributes.Contains(name) && IsValidXmlElementName(name)) AddAttribute(connectionElement, name, value);
            }
            if (provider == "DataConnectionBase" && !string.Equals(connection.Provider, provider, StringComparison.Ordinal)) AddAttribute(connectionElement, "Provider", connection.Provider);
            dictionary.Add(connectionElement);
            if (!string.IsNullOrWhiteSpace(connection.Name)) connectionElements[connection.Name] = connectionElement;
        }
        foreach (ReportDataSource source in report.DataSources)
        {
            string elementName = source.Kind == ReportDataSourceKind.Sql ? "TableDataSource" : "BusinessObjectDataSource";
            // 只保存模板自带的内联正文。运行时预览数据及文件路径不能由这个扩展转换为可读取的 JSON 源。
            bool inlineJson = source.Kind == ReportDataSourceKind.Json && ReportDataSource.StartsWithJsonContainer(source.Source);
            XElement sourceElement = new(elementName,
                new XAttribute("Name", source.Name), new XAttribute("Alias", string.IsNullOrWhiteSpace(source.Alias) ? source.Name : source.Alias),
                new XAttribute("ReferenceName", string.IsNullOrWhiteSpace(source.ReferenceName) ? (inlineJson ? source.Name : source.Source) : source.ReferenceName));
            if (inlineJson) sourceElement.SetAttributeValue("ArtsReport.InlineJson", source.Source);
            if (!source.Enabled) sourceElement.SetAttributeValue("Enabled", false);
            AddAttribute(sourceElement, "SelectCommand", source.Query);
            bool hasParentConnection = source.Kind == ReportDataSourceKind.Sql && !string.IsNullOrWhiteSpace(source.ConnectionName) && connectionElements.ContainsKey(source.ConnectionName);
            if (!hasParentConnection) AddAttribute(sourceElement, "Connection", source.ConnectionName);
            AddAttribute(sourceElement, "TableName", source.TableName);
            if (source.IsStoredProcedure)
            {
                AddAttribute(sourceElement, "CommandType", "StoredProcedure");
                AddAttribute(sourceElement, "ProcedureName", source.Query);
            }
            foreach (ReportDataParameter parameter in source.Parameters)
            {
                // 商业 FRX 的 CommandParameter.DataType 是 Provider 整数编码；旧 ArtsReport
                // 模板仍接受 CLR 类型名，但不能给原始数字加上 System. 前缀。
                string parameterType = int.TryParse(parameter.DataType, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    ? parameter.DataType : $"System.{NormalizeDataType(parameter.DataType)}";
                XElement parameterElement = new("CommandParameter", new XAttribute("Name", parameter.Name), new XAttribute("DataType", parameterType));
                AddAttribute(parameterElement, "Expression", ToFrxExpression(parameter.Expression));
                // 默认值是数据而非可选标签：空字符串和纯空白不能被通用 AddAttribute 过滤成 null。
                if (parameter.DefaultValue is not null) parameterElement.SetAttributeValue("DefaultValue", parameter.DefaultValue);
                if (parameter.Size != 0) parameterElement.SetAttributeValue("Size", parameter.Size);
                // FastReport CommandParameter 没有通用精度契约，使用本产品扩展名，不能伪装成原生属性。
                if (parameter.Precision is byte precision) parameterElement.SetAttributeValue("ArtsReport.Precision", precision);
                if (parameter.Scale is byte scale) parameterElement.SetAttributeValue("ArtsReport.Scale", scale);
                if (parameter.Direction != System.Data.ParameterDirection.Input) parameterElement.SetAttributeValue("Direction", parameter.Direction);
                sourceElement.Add(parameterElement);
            }
            foreach (ReportDataField field in source.Fields)
            {
                XElement columnElement = new(string.IsNullOrWhiteSpace(field.Expression) ? "Column" : "CalculatedColumn",
                    new XAttribute("Name", field.Name),
                    new XAttribute("Alias", string.IsNullOrWhiteSpace(field.DisplayName) ? field.Name : field.DisplayName),
                    new XAttribute("DataType", $"System.{NormalizeDataType(field.DataType)}"));
                AddAttribute(columnElement, "PropName", field.Path);
                AddAttribute(columnElement, "Expression", ToFrxCalculatedExpression(field.Expression, source.Name));
                if (!field.Enabled) columnElement.SetAttributeValue("Enabled", false);
                sourceElement.Add(columnElement);
            }
            // FastReport 把 SQL 表作为 DataConnectionBase 的子对象保存。保留该层级可让商业版设计器
            // 正确恢复 TableDataSource.Connection；没有有效连接的对象/旧模板数据源仍保持 Dictionary 顶层结构。
            if (hasParentConnection)
            {
                connectionElements[source.ConnectionName!].Add(sourceElement);
            }
            else
            {
                dictionary.Add(sourceElement);
            }
        }
        foreach (ReportDataRelation relation in report.DataRelations)
        {
            XElement relationElement = new("Relation", new XAttribute("Name", relation.Name), new XAttribute("ParentDataSource", relation.ParentDataSourceName), new XAttribute("ChildDataSource", relation.ChildDataSourceName), new XAttribute("ParentColumns", relation.ParentColumns), new XAttribute("ChildColumns", relation.ChildColumns), new XAttribute("Enabled", relation.Enabled));
            AddAttribute(relationElement, "ReferenceName", relation.ReferenceName);
            dictionary.Add(relationElement);
        }
        foreach (ReportParameter parameter in report.Parameters)
        {
            dictionary.Add(WriteReportParameter(parameter));
        }
        WriteTotals(dictionary, report);
        root.Add(dictionary);

        XElement styles = new("Styles");
        foreach (ReportStyle style in report.Styles)
        {
            XElement styleElement = new("Style", new XAttribute("Name", style.Name),
                new XAttribute("Font", FormatFont(style)), new XAttribute("TextFill", $"Solid {style.Foreground}"),
                new XAttribute("ApplyFont", style.ApplyFont), new XAttribute("ApplyTextFill", style.ApplyTextFill),
                new XAttribute("ApplyFill", style.ApplyFill), new XAttribute("ApplyBorder", style.ApplyBorder));
            if (!string.IsNullOrWhiteSpace(style.Background)) styleElement.Add(new XAttribute("Fill", $"Solid {style.Background}"));
            if (style.BorderLines != ReportBorderLines.None) styleElement.Add(new XAttribute("Border.Lines", style.BorderLines));
            styleElement.Add(new XAttribute("Border.Color", style.BorderColor), new XAttribute("Border.Width", FormatNumber(style.BorderWidth)));
            styles.Add(styleElement);
        }
        root.Add(styles);
        foreach (ReportPage page in report.Pages) root.Add(MapPageElement(page));
        foreach (var dialog in report.Dialogs) root.Add(WriteDialog(dialog, true));
        NormalizeWrittenLineHeights(root);
        return root;
    }

    private static XElement MapPageElement(ReportPage page)
    {
        XElement element = new("ReportPage", new XAttribute("Name", page.Name),
            new XAttribute("PaperWidth", FormatNumber(page.Settings.Width)), new XAttribute("PaperHeight", FormatNumber(page.Settings.Height)),
            new XAttribute("LeftMargin", FormatNumber(page.Settings.LeftMargin)), new XAttribute("RightMargin", FormatNumber(page.Settings.RightMargin)),
            new XAttribute("TopMargin", FormatNumber(page.Settings.TopMargin)), new XAttribute("BottomMargin", FormatNumber(page.Settings.BottomMargin)),
            new XAttribute("Landscape", page.Settings.Orientation == PageOrientation.Landscape));
        WritePageCommercialAttributes(element, page);
        WritePageColumns(page.Settings, element);
        AppendBandElements(element, page.Bands);
        return element;
    }

    /// <summary>
    /// 把统一模型中的平铺 Band 关系恢复为 FastReport 使用的嵌套结构。
    /// </summary>
    private static void AppendBandElements(XElement parent, IReadOnlyList<ReportBand> bands)
    {
        HashSet<ReportBand> written = [];
        AppendBandRange(parent, bands, 0, bands.Count, written);
    }

    private static void AppendBandRange(XElement parent, IReadOnlyList<ReportBand> bands, int start, int end, ISet<ReportBand> written)
    {
        for (int index = start; index < end; index++)
        {
            ReportBand band = bands[index];
            if (written.Contains(band)) continue;
            if (band.Kind is ReportBandKind.Data or ReportBandKind.Child or ReportBandKind.DataHeader or ReportBandKind.DataFooter && !string.IsNullOrWhiteSpace(band.ParentBandName)) continue;
            if (band.Kind == ReportBandKind.GroupFooter && !string.IsNullOrWhiteSpace(band.GroupHeaderName)) continue;

            XElement element = MapBandElement(band);
            parent.Add(element);
            written.Add(band);

            if (band.Kind == ReportBandKind.GroupHeader)
            {
                int footerIndex = FindGroupFooterIndex(bands, band, index + 1, end);
                int nestedEnd = footerIndex >= 0 ? footerIndex : FindNextPeerGroupIndex(bands, index + 1, end);
                AppendBandRange(element, bands, index + 1, nestedEnd, written);
                if (footerIndex >= 0)
                {
                    ReportBand footer = bands[footerIndex];
                    XElement footerElement = MapBandElement(footer);
                    element.Add(footerElement);
                    written.Add(footer);
                    AppendNestedBands(footerElement, footer, bands, written);
                    index = footerIndex;
                }
            }

            // 固定带也能有子带（含连续多级子带），不能在跳过已挂接子带后只递归数据带。
            AppendNestedBands(element, band, bands, written);
        }
    }

    private static void AppendNestedBands(XElement parent, ReportBand parentBand, IReadOnlyList<ReportBand> bands, ISet<ReportBand> written)
    {
        if (string.IsNullOrWhiteSpace(parentBand.Name)) return;
        foreach (ReportBand child in bands.Where(candidate =>
            (candidate.Kind == ReportBandKind.Child || (parentBand.Kind == ReportBandKind.Data
                && candidate.Kind is ReportBandKind.Data or ReportBandKind.DataHeader or ReportBandKind.DataFooter))
            && string.Equals(candidate.ParentBandName, parentBand.Name, StringComparison.OrdinalIgnoreCase)))
        {
            if (written.Contains(child)) continue;
            XElement childElement = MapBandElement(child, parent);
            parent.Add(childElement);
            written.Add(child);
            AppendNestedBands(childElement, child, bands, written);
        }
    }

    private static int FindGroupFooterIndex(IReadOnlyList<ReportBand> bands, ReportBand header, int start, int end)
    {
        for (int index = start; index < end; index++)
        {
            ReportBand candidate = bands[index];
            if (candidate.Kind == ReportBandKind.GroupFooter && string.Equals(candidate.GroupHeaderName, header.Name, StringComparison.OrdinalIgnoreCase)) return index;
        }
        return -1;
    }

    private static int FindNextPeerGroupIndex(IReadOnlyList<ReportBand> bands, int start, int end)
    {
        for (int index = start; index < end; index++)
        {
            if (bands[index].Kind == ReportBandKind.GroupHeader) return index;
        }
        return end;
    }
    /// <summary>从固定带的 PrintOn 标记读取奇偶页限制。首页和末页标记不会覆盖同组的奇偶页选择。</summary>
    private static ReportPageParity ReadPageParity(XElement band)
    {
        string? printOn = GetString(band, "PrintOn");
        if (string.IsNullOrWhiteSpace(printOn)) return ReportPageParity.All;
        string[] flags = printOn.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        bool odd = flags.Contains("OddPages", StringComparer.OrdinalIgnoreCase);
        bool even = flags.Contains("EvenPages", StringComparer.OrdinalIgnoreCase);
        if (odd == even) return ReportPageParity.All;
        return ConvertHeaderParity(odd ? ReportPageParity.Odd : ReportPageParity.Even, band.Name.LocalName, band.Parent);
    }

    /// <summary>WPF 原版 PreparedPages 的页眉和挂接子带按从零开始的纸张索引选择，设计器显示从一开始的页码。
    /// 导入和写出共用可逆变换，其他带继续使用原奇偶含义。</summary>
    private static ReportPageParity ConvertHeaderParity(ReportPageParity parity, string kind, XElement? parent)
    {
        if (parity == ReportPageParity.All || (kind != "PageHeaderBand" &&
            (kind != "ChildBand" || parent?.AncestorsAndSelf().Any(p => p.Name.LocalName == "PageHeaderBand") != true)))
            return parity;
        return parity == ReportPageParity.Odd ? ReportPageParity.Even : ReportPageParity.Odd;
    }

    private static XElement MapBandElement(ReportBand band, XElement? parent = null)
    {
        XElement element = new(MapBandElementName(band.Kind), new XAttribute("Name", band.Name),
            new XAttribute("Height", FormatNumber(ToFastReportUnits(band.Height))), new XAttribute("KeepTogether", band.KeepTogether),
            new XAttribute("KeepWithData", band.KeepWithData),
            new XAttribute("RepeatOnEveryPage", band.RepeatOnEveryPage), new XAttribute("StartNewPage", band.StartNewPage),
            new XAttribute("ResetPageNumber", band.ResetPageNumber),
            new XAttribute("PrintOnBottom", band.PrintOnBottom), new XAttribute("CanBreak", band.CanBreak));
        if (band.CanShrink) element.Add(new XAttribute("CanShrink", true));
        if (!band.Visible) element.Add(new XAttribute("Visible", false));
        if (band.PageParity != ReportPageParity.All)
            AddAttribute(element, "PrintOn", ConvertHeaderParity(band.PageParity, element.Name.LocalName, parent) == ReportPageParity.Odd
                ? "FirstPage, LastPage, OddPages" : "FirstPage, LastPage, EvenPages");
        AddAttribute(element, "BeforePrintEvent", band.BeforePrintEvent);
        AddAttribute(element, "Fill.Color", band.Background);
        WriteTexture(element, "Fill", band.TextureFill);
        AddAttribute(element, "EvenStyle", band.EvenStyleName);
        if (band.BorderLines != ReportBorderLines.None) AddAttribute(element, "Border.Lines", band.BorderLines.ToString());
        if (band.BorderColor != "#000000") AddAttribute(element, "Border.Color", band.BorderColor);
        if (band.BorderWidth != 1) AddAttribute(element, "Border.Width", FormatNumber(band.BorderWidth));
        if (band.BorderStyle != ReportBorderStyle.Solid) AddAttribute(element, "Border.Style", band.BorderStyle.ToString());
        if (band.Kind == ReportBandKind.Data && band.MaxRows > 0) element.Add(new XAttribute("MaxRows", band.MaxRows));
        if (band.Kind == ReportBandKind.Data && band.RowCount > 0) element.Add(new XAttribute("RowCount", band.RowCount));
        if (band.Kind == ReportBandKind.Data && band.PrintIfDataSourceEmpty) element.Add(new XAttribute("PrintIfDatasourceEmpty", true));
        if (band.Kind == ReportBandKind.Child && band.PrintIfDataBandEmpty) element.Add(new XAttribute("PrintIfDatabandEmpty", true));
        WriteBandStructure(band, element);
        if (band.Kind == ReportBandKind.Data && band.KeepDetail) element.Add(new XAttribute("KeepDetail", true));
        if (band.Kind == ReportBandKind.Data && band.ColumnCount > 1) element.Add(new XAttribute("Columns.Count", band.ColumnCount));
        if (band.Kind == ReportBandKind.Data && band.ColumnWidth > 0) element.Add(new XAttribute("Columns.Width", FormatNumber(ToFastReportUnits(band.ColumnWidth))));
        if (band.Kind == ReportBandKind.Data && (band.ColumnCount > 1 || band.ColumnLayout != DataBandColumnLayout.AcrossThenDown))
            element.Add(new XAttribute("Columns.Layout", band.ColumnLayout));
        AddAttribute(element, "DataSource", band.DataSourceName);
        AddAttribute(element, "Relation", band.RelationName);
        AddAttribute(element, "Filter", ToFrxDataExpression(band.FilterExpression, band.DataSourceName));
        AddAttribute(element, "Condition", ToFrxExpression(band.GroupExpression));
        AddAttribute(element, "OutlineExpression", ToFrxExpression(band.OutlineExpression));
        if (band.Sorts.Count > 0)
        {
            XElement sortCollection = new("Sort");
            foreach (ReportSortDefinition sort in band.Sorts.Where(item => !string.IsNullOrWhiteSpace(item.Expression) && item.Direction != ReportSortDirection.None))
            {
                sortCollection.Add(new XElement("Sort", new XAttribute("Expression", ToFrxDataExpression(sort.Expression, band.DataSourceName) ?? string.Empty), new XAttribute("Descending", sort.Direction == ReportSortDirection.Descending)));
            }
            if (sortCollection.HasElements) element.Add(sortCollection);
        }
        foreach (ReportComponent component in band.Components)
        {
            XElement? componentElement = MapComponentElement(component, band.DataSourceName);
            if (componentElement is not null) element.Add(componentElement);
        }
        return element;
    }

    private static XElement? MapComponentElement(ReportComponent component, string? bandDataSourceName)
    {
        XElement? element = component switch
        {
            ZipCodeObject zipCode => CreateZipCodeElement(zipCode, bandDataSourceName),
            TextObject text => CreateTextElement(text, bandDataSourceName),
            PictureObject picture => CreatePictureElement(picture, bandDataSourceName),
            TableObject table => CreateTableElement(table, bandDataSourceName),
            BarcodeObject barcode => CreateBarcodeElement(barcode, bandDataSourceName),
            MapObject map => CreateMapElement(map),
            DigitalSignatureObject => new XElement(nameof(DigitalSignatureObject)),
            ChartObject chart => CreateChartElement(chart),
            MatrixObject matrix => CreateMatrixElement(matrix),
            GaugeObject gauge => CreateGaugeElement(gauge, bandDataSourceName),
            RFIDLabel rfid => CreateRfidElement(rfid, bandDataSourceName),
            ShapeObject shape => CreateShapeElement(shape),
            LineObject line => CreateLineElement(line),
            CheckBoxObject checkBox => CreateCheckBoxElement(checkBox, bandDataSourceName),
            RichTextObject richText => CreateRichTextElement(richText, bandDataSourceName),
            SubreportObject subreport => new XElement("SubreportObject", OptionalAttribute("ReportPage", subreport.ReportPageName),
                subreport.PrintOnParent ? new XAttribute("PrintOnParent", true) : null,
                string.IsNullOrWhiteSpace(subreport.ReportPageName) ? OptionalAttribute("TemplateReference", subreport.TemplateReference) : null,
                OptionalAttribute("DataSource", subreport.DataSourceName)),
            ContainerObject container => new XElement("ContainerObject", container.Components
                .Select(child => MapComponentElement(child, bandDataSourceName))
                .Where(child => child is not null)),
            _ => null,
        };
        if (element is not null) AddCommonAttributes(element, component);
        return element;
    }

    /// <summary>写出 FastReport RichObject 的商业兼容属性，并保留原始 RTF 控制字。</summary>
    private static XElement CreateRichTextElement(RichTextObject richText, string? bandDataSourceName)
    {
        XElement element = new("RichObject",
            new XAttribute("Text", richText.Content),
            OptionalAttribute("DataColumn", ToFrxDataExpression(richText.Expression, bandDataSourceName)),
            new XAttribute("OldBreakStyle", richText.OldBreakStyle),
            new XAttribute("ConvertRichText", richText.ConvertRichText),
            new XAttribute("KeepExpressionFormat", richText.KeepExpressionFormat),
            new XAttribute("PicturesInParagraph", richText.PicturesInParagraph));
        if (richText.Formats is null || richText.Formats.Any(item => item is null))
            throw new ReportTemplateSerializationException("富文本表达式格式集合及其子项不能为空。");
        if (richText.Formats.Count > 0)
            element.Add(new XElement("Formats", richText.Formats.Select(WriteFormatItem)));
        return element;
    }

    /// <summary>写出 FastReport ZipCodeObject 的真实属性，并把毫米尺寸恢复为 96 DPI FRX 单位。</summary>
    private static XElement CreateZipCodeElement(ZipCodeObject zipCode, string? bandDataSourceName)
    {
        return new XElement("ZipCodeObject",
            new XAttribute("Text", zipCode.Text),
            OptionalAttribute("Expression", ToFrxDataExpression(zipCode.Expression, bandDataSourceName)),
            new XAttribute("SegmentCount", Math.Clamp(zipCode.SegmentCount, 1, 64)),
            new XAttribute("SegmentWidth", FormatNumber(ToFastReportUnits(zipCode.SegmentWidth))),
            new XAttribute("SegmentHeight", FormatNumber(ToFastReportUnits(zipCode.SegmentHeight))),
            new XAttribute("Spacing", FormatNumber(ToFastReportUnits(zipCode.Spacing))),
            new XAttribute("ShowGrid", zipCode.ShowGrid),
            new XAttribute("ShowMarkers", zipCode.ShowMarkers));
    }

    /// <summary>写出 FastReport 直线的方向、线帽和自定义虚线属性。</summary>
    private static XElement CreateLineElement(LineObject line, bool prepared = false)
    {
        XElement element = new("LineObject",
            new XAttribute("Border.Color", line.Color),
            new XAttribute("Border.Width", FormatStrokePixelWidth(line.StrokeWidth)),
            new XAttribute("Diagonal", line.Diagonal),
            new XAttribute("Reverse", line.Reverse),
            new XAttribute("StartCap.Style", line.StartCap.Style),
            new XAttribute("StartCap.Width", FormatNumber(Math.Max(.1, line.StartCap.Width))),
            new XAttribute("StartCap.Height", FormatNumber(Math.Max(.1, line.StartCap.Height))),
            new XAttribute("EndCap.Style", line.EndCap.Style),
            new XAttribute("EndCap.Width", FormatNumber(Math.Max(.1, line.EndCap.Width))),
            new XAttribute("EndCap.Height", FormatNumber(Math.Max(.1, line.EndCap.Height))));
        IReadOnlyList<double> dashPattern = NormalizeFrxDashPattern(line.DashPattern);
        if (dashPattern.Count > 0)
        {
            // 原生模板保留可编辑的命名样式，同时让旧读取器继续按显式节奏读取。准备文件只写既有的节奏字段。
            ReportBorderStyle style = LineDashPattern.GetStyle(dashPattern);
            if (!prepared && style != ReportBorderStyle.Custom) element.Add(new XAttribute("Border.Style", style));
            element.Add(new XAttribute("DashPattern", string.Join(", ", dashPattern.Select(value => value.ToString("R", CultureInfo.InvariantCulture)))));
        }
        return element;
    }

    /// <summary>写出 TextObject，并按其 Brackets 将内部 Fields 引用恢复为当前 FastReport 数据源。</summary>
    private static XElement CreateTextElement(TextObject text, string? bandDataSourceName)
    {
        string frxText = !string.IsNullOrWhiteSpace(text.Expression)
            ? ToFrxTextExpression(text.Expression, bandDataSourceName, text.Brackets)
            : text.AllowExpressions ? ToFrxInlineText(text.Text, bandDataSourceName, text.Brackets) : text.Text;
        XElement element = new(text is CellularTextObject ? "CellularTextObject" : "TextObject", new XAttribute("Text", frxText),
            new XAttribute("HorzAlign", text.HorizontalAlignment), new XAttribute("VertAlign", text.VerticalAlignment), new XAttribute("WordWrap", text.WordWrap),
            new XAttribute("AutoWidth", text.AutoWidth), new XAttribute("AllowExpressions", text.AllowExpressions), new XAttribute("Brackets", NormalizeBrackets(text.Brackets)),
            new XAttribute("HideZeros", text.HideZeros), OptionalAttribute("HideValue", text.HideValue), OptionalAttribute("NullValue", text.NullValue),
            new XAttribute("Angle", FormatNumber(text.Angle)), new XAttribute("Trimming", text.Trimming), new XAttribute("AutoShrink", text.AutoShrink),
            new XAttribute("AutoShrinkMinSize", FormatNumber(text.AutoShrinkMinSize)),
            new XAttribute("LineHeight", FormatNumber(LayoutUnitConverter.MillimetersToPixels(text.FixedLineHeight))),
            new XAttribute("ArtsReport.LineHeightRatio", text.LineHeight.ToString("R", CultureInfo.InvariantCulture)),
            text.FixedLineHeight > 0 ? new XAttribute("ArtsReport.FixedLineHeight", text.FixedLineHeight.ToString("R", CultureInfo.InvariantCulture)) : null,
            new XAttribute("Duplicates", text.Duplicates), OptionalAttribute("Format.Format", text.FormatString));
        if (text.HtmlTags) element.SetAttributeValue("TextRenderType", "HtmlTags");
        if (text.RowStepX != 0 || text.ScriptEvents.Any(binding => binding.EventName == "BeforePrint"))
        {
            if (!double.IsFinite(text.RowStepX)) throw new ReportTemplateSerializationException($"文本 {text.Name} 的横向步长必须为有限数值。");
            element.SetAttributeValue("ArtsReport.RowStepX", text.RowStepX.ToString("R", CultureInfo.InvariantCulture));
        }
        if (text is CellularTextObject cellular)
        {
            if (cellular.CellBorderStyle != ReportBorderStyle.Solid)
                element.SetAttributeValue("Border.Style", cellular.CellBorderStyle.ToString());
            element.SetAttributeValue("CellWidth", FormatNumber(ToFastReportUnits(cellular.CellWidth)));
            element.SetAttributeValue("CellHeight", FormatNumber(ToFastReportUnits(cellular.CellHeight)));
            element.SetAttributeValue("HorzSpacing", FormatNumber(ToFastReportUnits(cellular.HorizontalSpacing)));
            element.SetAttributeValue("VertSpacing", FormatNumber(ToFastReportUnits(cellular.VerticalSpacing)));
        }
        else WritePadding(element, text.Padding);
        element.Add(WriteHighlights(text.ConditionalFormats));
        WriteNativeFormat(element, text.NumberFormat, text.ValueFormat, text.FormatString, text.AdditionalFormats ?? throw new ReportTemplateSerializationException("后续表达式格式集合不能为null。"));
        return element;
    }

    /// <summary>把统一模型中的纯表达式转换为指定 FRX 文本括号。</summary>
    private static string ToFrxTextExpression(string expression, string? dataSourceName, string brackets)
    {
        string normalized = ToFrxDataExpression(expression, dataSourceName) ?? expression;
        (string open, string close) = GetBracketPair(brackets);
        // 首尾恰为方括号不代表整体已包裹：[A] + [B]是两个片段，必须再包一层才是整条算式。
        // 复用正文配对器，避免误截嵌套、字面量或注释中的括号；自定义Brackets只替换真实外层。
        string inner = IsPureExpression(normalized)
            ? normalized[1..^1]
            : normalized;
        return $"{open}{inner}{close}";
    }

    /// <summary>逐段恢复混合文本中的数据源名称，同时保留模板选择的表达式括号。</summary>
    private static string ToFrxInlineText(string text, string? dataSourceName, string brackets)
    {
        (string open, string close) = GetBracketPair(brackets);
        return ReplaceBracketExpressions(text, open, close, inner => ToFrxTextExpression($"[{inner}]", dataSourceName, brackets));
    }

    private static XElement CreatePictureElement(PictureObject picture, string? bandDataSourceName)
    {
        double transparency = double.IsFinite(picture.Transparency) ? Math.Clamp(picture.Transparency, 0, 1) : 0;
        XElement element = new("PictureObject", new XAttribute("SizeMode", picture.SizeMode switch { PictureSizeMode.Stretch => "StretchImage", PictureSizeMode.Normal => "Normal", _ => "Zoom" }),
            OptionalAttribute("ArtsReport.SizeMode", picture.SizeMode == PictureSizeMode.Cover ? nameof(PictureSizeMode.Cover) : null),
            new XAttribute("Stretch", picture.SizeMode is PictureSizeMode.Stretch or PictureSizeMode.Contain),
            new XAttribute("KeepAspectRatio", picture.SizeMode == PictureSizeMode.Contain),
            new XAttribute("ImageAlign", picture.ImageAlign),
            new XAttribute("Shape", picture.Shape),
            new XAttribute("MaxWidth", FormatNumber(ToFastReportUnits(picture.MaxWidth))),
            new XAttribute("MaxHeight", FormatNumber(ToFastReportUnits(picture.MaxHeight))),
            new XAttribute("ShowErrorImage", picture.ShowErrorImage),
            new XAttribute("Angle", picture.Angle),
            new XAttribute("Grayscale", picture.Grayscale),
            new XAttribute("Transparency", FormatNumber(transparency)),
            new XAttribute("Tile", picture.Tile),
            new XAttribute("Padding", string.Join(", ", new[] { picture.Padding.Left, picture.Padding.Top, picture.Padding.Right, picture.Padding.Bottom }.Select(value => FormatNumber(ToFastReportUnits(double.IsFinite(value) ? Math.Max(0, value) : 0))))));
        if (!TryWriteEmbeddedSvg(element, picture))
            WritePictureSource(element, picture, bandDataSourceName);
        AddAttribute(element, "ImageSourceExpression", ToFrxDataExpression(picture.ImageSourceExpression, bandDataSourceName));
        AddAttribute(element, "TransparentColor", picture.TransparentColor);
        return element;
    }

    /// <summary>写出 FastReport CheckBoxObject 的状态符号、笔画比例和交互元数据。</summary>
    private static XElement CreateCheckBoxElement(CheckBoxObject checkBox, string? bandDataSourceName)
    {
        var element = new XElement("CheckBoxObject",
            new XAttribute("Checked", checkBox.IsChecked),
            OptionalAttribute("DataColumn", ToFrxDataExpression(checkBox.Expression, bandDataSourceName)),
            OptionalAttribute("Text", checkBox.Text),
            new XAttribute("CheckColor", checkBox.CheckColor),
            new XAttribute("CheckedSymbol", checkBox.CheckedSymbol),
            new XAttribute("UncheckedSymbol", checkBox.UncheckedSymbol),
            new XAttribute("CheckWidthRatio", FormatNumber(Math.Clamp(checkBox.CheckWidthRatio, .2, 2))),
            new XAttribute("HideIfUnchecked", checkBox.HideIfUnchecked),
            new XAttribute("Editable", checkBox.Editable));
        // 准备页只保留已求值的符号，未配置的设计属性不应写入共享的 FPX 叶节点。
        AddAttribute(element, "ArtsReport.DetailBand", checkBox.DetailBandName);
        AddAttribute(element, "ArtsReport.DetailKey", checkBox.DetailKeyField);
        if (checkBox.DetailBandName is { Length: > 0 } && checkBox.DetailKeyField is { Length: > 0 } key &&
            !string.IsNullOrWhiteSpace(bandDataSourceName) && checkBox.ScriptEvents.Any(item => item.EventName == "Click"))
        {
            element.SetAttributeValue("Hyperlink.Kind", "Custom");
            element.SetAttributeValue("Hyperlink.Expression", $"[{bandDataSourceName}.{key}]");
        }
        return element;
    }

    private static XElement CreateTableElement(TableObject table, string? bandDataSourceName)
    {
        if (table.HeaderColumnCount < 0 || !Enum.IsDefined(table.PageOrder)) throw new ReportTemplateSerializationException("固定重复列数或宽表分页顺序无效，未写出模板。");
        XElement element = new("TableObject", new XAttribute("RepeatHeaders", table.RepeatHeader));
        element.SetAttributeValue("RepeatRowHeaders", table.RepeatRowHeaders);
        element.SetAttributeValue("RepeatColumnHeaders", table.RepeatColumnHeaders);
        element.SetAttributeValue("ArtsReport.SplitRowSpans", table.CanBreak);
        element.SetAttributeValue("FixedColumns", table.HeaderColumnCount);
        element.SetAttributeValue("Layout", table.PageOrder);
        if (table.WrappedGap != 0) element.SetAttributeValue("WrappedGap", FormatNumber(ToFastReportUnits(table.WrappedGap)));
        element.SetAttributeValue("ArtsReport.HorizontalPagination", table.HorizontalPagination);
        if (table.HeaderRowCount is null) element.SetAttributeValue("ArtsReport.LegacyHeaderRow", true);
        if (table.HeaderRowCount is { } headerCount)
        {
            _ = table.GetEffectiveHeaderRowCount();
            element.SetAttributeValue("FixedRows", headerCount);
        }
        int effectiveColumnCount = Math.Max(table.Columns.Count, table.Rows.Select(row => row.Cells.Sum(cell => Math.Max(1, cell.ColumnSpan))).DefaultIfEmpty(0).Max());
        double automaticWidth = effectiveColumnCount > 0 ? table.Width / effectiveColumnCount : 0;
        for (int columnIndex = 0; columnIndex < effectiveColumnCount; columnIndex++)
        {
            TableColumn? column = table.Columns.ElementAtOrDefault(columnIndex);
            string name = string.IsNullOrWhiteSpace(column?.Name) ? $"Column{columnIndex + 1}" : column.Name;
            double width = column?.Width is > 0 ? column.Width : automaticWidth;
            XElement columnElement = new("TableColumn", new XAttribute("Name", name), new XAttribute("Width", FormatNumber(ToFastReportUnits(width))),
                new XAttribute("AutoSize", column?.AutoSize ?? false), new XAttribute("MinWidth", FormatNumber(ToFastReportUnits(column?.MinWidth ?? 0))),
                new XAttribute("MaxWidth", column?.MaxWidth is { } maximum ? FormatNumber(ToFastReportUnits(maximum)) : float.MaxValue.ToString("R", CultureInfo.InvariantCulture)));
            if (column?.MaxWidth is null) columnElement.SetAttributeValue("ArtsReport.UnlimitedColumnWidth", true);
            columnElement.SetAttributeValue("PageBreak", column?.PageBreak ?? false);
            columnElement.SetAttributeValue("KeepColumns", column?.KeepColumns ?? 0);
            element.Add(columnElement);
        }
        WritePhysicalTableRows(element, table, effectiveColumnCount, bandDataSourceName);
        return element;
    }

    /// <summary>将统一表格单元格写为 FastReport TableCell，并保留结构化导出所需的常用样式。</summary>
    private static XElement CreateTableCellElement(TableCell cell, string? bandDataSourceName, TableObject? table = null, bool matrixHeader = false)
    {
        XElement element = new("TableCell", new XAttribute("Text", cell.AllowExpressions
            ? !string.IsNullOrWhiteSpace(cell.Expression) ? ToFrxTextExpression(cell.Expression, bandDataSourceName, "[,]") : ToFrxInlineText(cell.Text, bandDataSourceName, "[,]")
            : cell.Expression ?? cell.Text), new XAttribute("AllowExpressions", cell.AllowExpressions),
            new XAttribute("WordWrap", cell.WordWrap),
            new XAttribute("CanBreak", cell.CanBreak),
            new XAttribute("ColSpan", cell.ColumnSpan), new XAttribute("RowSpan", cell.RowSpan),
            new XAttribute("HorzAlign", cell.HorizontalAlignment), new XAttribute("VertAlign", cell.VerticalAlignment));
        AddAttribute(element, "Format.Format", cell.FormatString);
        AddAttribute(element, "Name", cell.Name);
        WriteTableCellBorderSides(element, cell, table);
        if (cell.BorderStyle is { } borderStyle) element.SetAttributeValue("Border.Style", borderStyle);
        WritePadding(element, cell.Padding);
        WriteNativeFormat(element, cell.NumberFormat, cell.ValueFormat, cell.FormatString, cell.AdditionalFormats ?? throw new ReportTemplateSerializationException("后续表达式格式集合不能为null。"));
        element.Add(WriteHighlights(cell.ConditionalFormats));
        AddAttribute(element, "Font", FormatTableCellFont(cell));
        AddAttribute(element, "TextFill", cell.Foreground is null ? null : $"Solid {cell.Foreground}");
        AddAttribute(element, "Fill", cell.Background is null ? null : $"Solid {cell.Background}");
        if (cell.BorderLines is not null) AddAttribute(element, "Border.Lines", cell.BorderLines.Value.ToString());
        AddAttribute(element, "Border.Color", cell.BorderColor);
        if (cell.BorderWidth is not null) AddAttribute(element, "Border.Width", FormatNumber(cell.BorderWidth.Value));
        foreach (ReportComponent component in cell.Components ?? throw new ReportTemplateSerializationException($"单元格“{cell.Name}”的子对象集合不能为空引用。"))
        {
            // 单层矩阵标题格可按分组首记录加载字段图片，其他矩阵角色仍不得写出无法布局的对象。
            if (table is null && !(matrixHeader && component is PictureObject) || !TableCell.SupportsComponent(component))
                throw new ReportTemplateSerializationException($"单元格“{cell.Name}”不支持此内嵌对象，未写出模板。");
            element.Add(MapComponentElement(component, bandDataSourceName)
                ?? throw new ReportTemplateSerializationException($"单元格“{cell.Name}”的内嵌对象“{component.Name}”无法写出。"));
        }
        return element;
    }

    /// <summary>把单元格字体覆盖转换为 FastReport Font 属性。</summary>
    private static string? FormatTableCellFont(TableCell cell)
    {
        if (cell.FontFamily is null && cell.FontSize is null && cell.Bold is null && cell.Italic is null) return null;
        List<string> parts = [cell.FontFamily ?? "Arial", $"{FormatNumber(cell.FontSize ?? 10)}pt"];
        List<string> styles = [];
        if (cell.Bold == true) styles.Add("Bold");
        if (cell.Italic == true) styles.Add("Italic");
        if (styles.Count > 0) parts.Add($"style={string.Join("|", styles)}");
        return string.Join(", ", parts);
    }
    /// <summary>写出图表及全部命名系列，同时保留旧单系列属性供 FastReport 旧模板读取。</summary>
    private static XElement CreateChartElement(ChartObject chart)
    {
        XElement element = new("MSChartObject", new XAttribute("Title", chart.Title), new XAttribute("ChartType", chart.Kind),
            OptionalAttribute("Filter", ToFrxExpression(chart.FilterExpression)),
            OptionalAttribute("DataSource", chart.DataSourceName), OptionalAttribute("CategoryExpression", ToFrxDataExpression(chart.CategoryExpression, chart.DataSourceName)),
            OptionalAttribute("ValueExpression", ToFrxExpression(chart.ValueExpression)), new XAttribute("ShowLegend", chart.ShowLegend),
            new XAttribute("Legend.Position", chart.LegendPosition), OptionalAttribute("CategoryAxis.Title", chart.CategoryAxisTitle),
            OptionalAttribute("ValueAxis.Title", chart.ValueAxisTitle), new XAttribute("ValueAxis.ShowGridLines", chart.ShowMajorGridLines),
            new XAttribute("ValueAxis.ShowMinorGridLines", chart.ShowMinorGridLines), OptionalAttribute("ValueAxis.Minimum", chart.ValueAxisMinimum?.ToString("R", CultureInfo.InvariantCulture)),
            OptionalAttribute("ValueAxis.Maximum", chart.ValueAxisMaximum?.ToString("R", CultureInfo.InvariantCulture)), OptionalAttribute("ValueAxis.MajorUnit", chart.ValueAxisMajorUnit?.ToString("R", CultureInfo.InvariantCulture)),
            OptionalAttribute("ValueAxis.MinorUnit", chart.ValueAxisMinorUnit?.ToString("R", CultureInfo.InvariantCulture)), OptionalAttribute("ValueAxis.NumberFormat", chart.ValueAxisNumberFormat));
        XElement seriesData = new("SeriesData");
        foreach (ChartSeriesDefinition series in chart.Series.Where(series =>
            !string.IsNullOrWhiteSpace(series.ValueExpression) || series.FrxOptions.ContainsKey("StaticPoints")))
        {
            // FastReport 商业模板通常把系列放在 SeriesData 容器中；同时写出 ValueColumn 和 Label，便于原生设计器继续编辑绑定。
            string? dataSourceName = string.IsNullOrWhiteSpace(series.DataSourceName) ? chart.DataSourceName : series.DataSourceName;
            string? categoryExpression = string.IsNullOrWhiteSpace(series.CategoryExpression) ? chart.CategoryExpression : series.CategoryExpression;
            XElement seriesElement = new("Series", OptionalAttribute("Name", series.Name), new XAttribute("SeriesType", series.Kind ?? chart.Kind),
                OptionalAttribute("DataSource", dataSourceName), OptionalAttribute("ValueExpression", ToFrxDataExpression(series.ValueExpression, dataSourceName)),
                OptionalAttribute("ValueColumn", ToFrxDataExpression(series.ValueExpression, dataSourceName)),
                OptionalAttribute("Label", ToFrxDataExpression(categoryExpression, dataSourceName)), OptionalAttribute("Color", series.Color),
                OptionalAttribute("MarkerStyle", series.MarkerStyle));
            foreach ((string name, string value) in series.FrxOptions.OrderBy(option => option.Key, StringComparer.Ordinal))
            {
                // 强类型属性由上方统一写出；扩展包只恢复当前版本未知的商业版或插件字段。
                if (!KnownChartSeriesAttributes.Contains(name) && IsValidXmlElementName(name)) AddAttribute(seriesElement, name, value);
            }
            seriesData.Add(seriesElement);
        }
        if (seriesData.HasElements) element.Add(seriesData);
        return element;
    }    private static XElement CreateMatrixElement(MatrixObject matrix)
    {
        IReadOnlyList<MatrixDimensionDefinition> rows = matrix.RowDimensions.Count > 0
            ? matrix.RowDimensions
            : string.IsNullOrWhiteSpace(matrix.RowExpression) ? [] : [new MatrixDimensionDefinition { Expression = matrix.RowExpression }];
        IReadOnlyList<MatrixDimensionDefinition> columns = matrix.ColumnDimensions.Count > 0
            ? matrix.ColumnDimensions
            : string.IsNullOrWhiteSpace(matrix.ColumnExpression) ? [] : [new MatrixDimensionDefinition { Expression = matrix.ColumnExpression }];
        XElement element = new("MatrixObject", OptionalAttribute("DataSource", matrix.DataSourceName),
            OptionalAttribute("Filter", ToFrxDataExpression(matrix.FilterExpression, matrix.DataSourceName)),
            OptionalAttribute("RowExpression", ToFrxExpression(rows.FirstOrDefault()?.Expression)),
            OptionalAttribute("ColumnExpression", ToFrxExpression(columns.FirstOrDefault()?.Expression)),
            OptionalAttribute("ValueExpression", ToFrxExpression(matrix.ValueExpression)), new XAttribute("AggregateFunction", matrix.AggregateKind),
            OptionalAttribute("ArtsReport.ValueFormat", matrix.ValueFormat), OptionalAttribute("ArtsReport.ExcelNumberFormat", matrix.ExcelNumberFormat),
            new XAttribute("ArtsReport.RowHeaderMinWidth", matrix.RowHeaderMinWidth.ToString("R", CultureInfo.InvariantCulture)),
            new XAttribute("ArtsReport.DataColumnMinWidth", matrix.DataColumnMinWidth.ToString("R", CultureInfo.InvariantCulture)),
            new XAttribute("ArtsReport.HorizontalPagination", matrix.HorizontalPagination),
            new XAttribute("ArtsReport.AutoSize", matrix.AutoSize),
            new XAttribute("ArtsReport.MergeRowHeaders", matrix.MergeRowHeaders),
            new XAttribute("ArtsReport.NativeRowHeaders", matrix.UseNativeRowHeaders),
            new XAttribute("ArtsReport.NativeColumnHeaders", matrix.UseNativeColumnHeaders),
            new XAttribute("ArtsReport.NativeCorner", matrix.UseNativeCorner),
            new XAttribute("ShowRowTotal", matrix.ShowRowTotals), new XAttribute("ShowColumnTotal", matrix.ShowColumnTotals), new XAttribute("ShowSubtotal", matrix.ShowSubtotals),
            new XAttribute("SubtotalText", matrix.SubtotalText), new XAttribute("ShowColumnSubtotal", matrix.ShowColumnSubtotals), new XAttribute("ColumnSubtotalText", matrix.ColumnSubtotalText),
            new XAttribute("CornerText", matrix.CornerText), new XAttribute("NullText", matrix.NullDimensionText),
            new XAttribute("EmptyText", matrix.EmptyCellText), new XAttribute("TotalText", matrix.TotalText));
        foreach (MatrixDimensionDefinition row in rows) element.Add(CreateMatrixDimensionElement("MatrixRow", row));
        foreach (MatrixDimensionDefinition column in columns) element.Add(CreateMatrixDimensionElement("MatrixColumn", column));
        element.Add(new XElement("MatrixCell", OptionalAttribute("Expression", ToFrxExpression(matrix.ValueExpression)), new XAttribute("AggregateFunction", matrix.AggregateKind)));
        if (matrix.RowMeasures.Count > 0) element.Add(WriteMatrixRowMeasures(matrix.RowMeasures));
        WriteMatrixCellActions(element, matrix);
        if (matrix.MeasuresSideBySide) element.Add(new XAttribute("CellsSideBySide", true));
        if (matrix.MeasureHeaderText != "指标") element.Add(new XAttribute("ArtsReport.MeasureHeaderText", matrix.MeasureHeaderText));
        if (matrix.MeasureHeaderSize is { } size) element.Add(WriteMatrixSize("ArtsReport.MeasureHeaderSize", size));
        if (!string.IsNullOrEmpty(matrix.Title)) element.Add(new XAttribute("ArtsReport.MatrixTitle", matrix.Title));
        if (matrix.SteppedRows) element.Add(new XAttribute("ArtsReport.SteppedRows", true));
        if (matrix.ShowChildMonthNames) element.Add(new XAttribute("ArtsReport.ShowChildMonthNames", true));
        foreach (var comparison in matrix.ColumnComparisons) element.Add(WriteMatrixComparison(comparison));
        if (matrix.Advanced is { } advanced) element.Add(WriteAdvancedOptions(advanced));
        foreach (MatrixCellStyleRule rule in matrix.CellStyleRules) element.Add(CreateMatrixCellStyleElement(rule));
        if (matrix.ColumnSizes is not null) element.Add(CreateMatrixColumnSizesElement(matrix.ColumnSizes));
        if (matrix.Appearance is not null) element.Add(CreateMatrixAppearanceElement(matrix.Appearance));
        return element;
    }

    /// <summary>把 Matrix 聚合值条件样式写入可双向保留的 FRX 扩展节点。</summary>
    private static XElement CreateMatrixCellStyleElement(MatrixCellStyleRule rule)
    {
        XElement element = new("MatrixCellStyle", new XAttribute("Name", rule.Name), new XAttribute("Target", rule.Target));
        if (rule.MinimumValue is not null) element.Add(new XAttribute("Minimum", FormatNumber(rule.MinimumValue.Value)));
        if (rule.MaximumValue is not null) element.Add(new XAttribute("Maximum", FormatNumber(rule.MaximumValue.Value)));
        AddAttribute(element, "TextFill", rule.Foreground is null ? null : $"Solid {rule.Foreground}");
        AddAttribute(element, "Fill", rule.Background is null ? null : $"Solid {rule.Background}");
        if (rule.FontSize is not null) element.Add(new XAttribute("FontSize", FormatNumber(rule.FontSize.Value)));
        if (rule.Bold is not null) element.Add(new XAttribute("Bold", rule.Bold.Value));
        if (rule.Italic is not null) element.Add(new XAttribute("Italic", rule.Italic.Value));
        return element;
    }
    /// <summary>把一个 Matrix 维度写为 FastReport 子元素并保留标题和排序。</summary>
    private static XElement CreateMatrixDimensionElement(string elementName, MatrixDimensionDefinition dimension)
    {
        return new XElement(elementName, OptionalAttribute("Expression", ToFrxExpression(dimension.Expression)), OptionalAttribute("Title", dimension.Title),
            new XAttribute("Sort", dimension.SortDirection), dimension.SortByTotal ? new XAttribute("ArtsReport.SortByTotal", true) : null,
            dimension.DisplayLabels.Select(label => new XElement("ArtsReport.DisplayLabel", label)));
    }
    /// <summary>保留细线和反向线的有效位移，防止极短线保存后退化为两轴都为零。其它组件沿用原有几何精度。</summary>
    /// <param name="component">当前模板组件。</param>
    /// <param name="position">毫米坐标或位移。</param>
    /// <returns>FRX 的原生几何数值。</returns>
    private static string FormatComponentCoordinate(ReportComponent component, double position)
    {
        double value = ToFastReportUnits(position);
        return component is LineObject ? value.ToString("G15", CultureInfo.InvariantCulture) : FormatNumber(value);
    }

    private static void AddCommonAttributes(XElement element, ReportComponent component)
    {
        element.Add(new XAttribute("Name", component.Name), new XAttribute("Left", FormatComponentCoordinate(component, component.Left)),
            new XAttribute("Top", FormatComponentCoordinate(component, component.Top)), new XAttribute("Width", FormatComponentCoordinate(component, component.Width)),
            new XAttribute("Height", FormatComponentCoordinate(component, component.Height)), new XAttribute("CanGrow", component.CanGrow),
            new XAttribute("CanShrink", component.CanShrink), new XAttribute("GrowToBottom", component.GrowToBottom),
            new XAttribute("ShiftMode", component.ShiftMode), new XAttribute("Anchor", component.Anchor), new XAttribute("Dock", component.Dock),
            new XAttribute("CanBreak", component is TableObject table ? table.VerticalPagination : component.CanBreak), new XAttribute("Visible", component.IsVisible));
        AddAttribute(element, "Style", component.StyleName);
        if (component.RepeatedBandOnly) AddAttribute(element, "PrintOn", "RepeatedBand");
        if (component.IsLocked) AddAttribute(element, "Restrictions", "DontMove, DontResize, DontDelete");
        AddAttribute(element, "Font", FormatComponentFont(component));
        WriteComponentFontInheritance(element, component);
        AddAttribute(element, "TextFill", component.Foreground is null ? null : $"Solid {component.Foreground}");
        // ShapeObject 的 Fill 由 FillColor 专用映射写出；再次添加通用 Background 会产生重复 XML Attribute。
        if (component is TextObject { Editable: true }) element.SetAttributeValue("Editable", true);
        if (component is not ShapeObject && component.GlassBlend > 0 && component.Background is not null)
        {
            AddAttribute(element, "Fill", "Glass");
            AddAttribute(element, "Fill.Color", component.Background);
            AddAttribute(element, "Fill.Blend", FormatNumber(Math.Clamp(component.GlassBlend, 0, 1)));
            AddAttribute(element, "Fill.Hatch", "false");
        }
        else if (component is not ShapeObject) AddAttribute(element, "Fill", component.Background is null ? null : $"Solid {component.Background}");
        WriteTexture(element, "Fill", component.TextureFill);
        WriteTexture(element, "TextFill", component.TextTextureFill);
        // 表格/交叉表和分格字的颜色与线宽也用于独立格框，即使组件没有整体外框也不能省略。
        if (component is not ShapeObject and not LineObject &&
            (component.BorderLines != ReportBorderLines.None || component is TableObject or MatrixObject or CellularTextObject))
        {
            AddAttribute(element, "Border.Lines", component.BorderLines.ToString());
            AddAttribute(element, "Border.Color", component.BorderColor);
            AddAttribute(element, "Border.Width", FormatNumber(component.BorderWidth));
        }
        foreach (ReportScriptEventBinding binding in component.ScriptEvents)
        {
            if (!string.IsNullOrWhiteSpace(binding.EventName) && !string.IsNullOrWhiteSpace(binding.Code)) AddAttribute(element, binding.EventName + "Event", binding.Code);
        }
        WriteComponentCommercialAttributes(element, component);
    }

    private static XAttribute OptionalAttribute(string name, string? value) => new(name, value ?? string.Empty);

    private static void AddAttribute(XElement element, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) element.Add(new XAttribute(name, value));
    }

    private static string? FormatComponentFont(ReportComponent component)
    {
        bool underline = component is TextObject { Underline: true } and not (CellularTextObject or ZipCodeObject);
        if (!underline && component.FontFamily is null && component.FontSize is null && component.Bold is null && component.Italic is null) return null;
        List<string> parts = [component.FontFamily ?? "Arial", $"{(component.FontSize ?? 10).ToString("R", CultureInfo.InvariantCulture)}pt"];
        List<string> styles = [];
        if (component.Bold == true) styles.Add("Bold");
        if (component.Italic == true) styles.Add("Italic");
        if (underline) styles.Add("Underline");
        if (styles.Count > 0) parts.Add($"style={string.Join(", ", styles)}");
        return string.Join(", ", parts);
    }
    private static string FormatFont(ReportStyle style)
    {
        List<string> parts = [style.FontFamily, $"{style.FontSize.ToString("R", CultureInfo.InvariantCulture)}pt"];
        List<string> styles = [];
        if (style.Bold) styles.Add("Bold");
        if (style.Italic) styles.Add("Italic");
        if (style.Underline) styles.Add("Underline");
        if (styles.Count > 0) parts.Add($"style={string.Join(", ", styles)}");
        return string.Join(", ", parts);
    }

    private static string MapBandElementName(ReportBandKind kind) => kind switch
    {
        ReportBandKind.ReportTitle => "ReportTitleBand", ReportBandKind.PageHeader => "PageHeaderBand",
        ReportBandKind.Overlay => "OverlayBand",
        ReportBandKind.GroupHeader => "GroupHeaderBand", ReportBandKind.GroupFooter => "GroupFooterBand",
        ReportBandKind.PageFooter => "PageFooterBand", ReportBandKind.ReportSummary => "ReportSummaryBand",
        ReportBandKind.DataHeader => "DataHeaderBand", ReportBandKind.DataFooter => "DataFooterBand",
        ReportBandKind.ColumnHeader => "ColumnHeaderBand", ReportBandKind.ColumnFooter => "ColumnFooterBand",
        ReportBandKind.Child => "ChildBand", _ => "DataBand",
    };

    /// <summary>返回编码类型在原生条码组件中的名称，供模板写出和浏览器扩展编码共用。</summary>
    /// <param name="kind">当前组件指定的码制。</param>
    /// <returns>与条码类型一一对应的原生名称。</returns>
    public static string MapBarcodeName(BarcodeKind kind) => kind switch
    {
        BarcodeKind.Industrial2Of5 => "2/5 Industrial",
        BarcodeKind.Matrix2Of5 => "2/5 Matrix",
        BarcodeKind.DeutscheIdentcode => "Deutsche Identcode",
        BarcodeKind.DeutscheLeitcode => "Deutsche Leitcode",
        BarcodeKind.Msi => "MSI",
        BarcodeKind.Plessey => "Plessey",
        BarcodeKind.PostNet => "PostNet",
        BarcodeKind.UspsIntelligentMail => "Intelligent Mail (USPS)",
        BarcodeKind.JapanPost => "Japan Post 4 State Code",
        BarcodeKind.MaxiCode => "MaxiCode",
        BarcodeKind.Aztec => "Aztec",
        BarcodeKind.Code39Extended => "Code39 Extended",
        BarcodeKind.Code93Extended => "Code93 Extended",
        BarcodeKind.Code39 => "Code39",
        BarcodeKind.Ean13 => "EAN13",
        BarcodeKind.QrCode => "QR Code",
        BarcodeKind.Ean8 => "EAN8",
        BarcodeKind.UpcA => "UPC-A",
        BarcodeKind.UpcE0 => "UPC-E0",
        BarcodeKind.UpcE1 => "UPC-E1",
        BarcodeKind.Supplement2 => "Supplement 2",
        BarcodeKind.Supplement5 => "Supplement 5",
        BarcodeKind.Itf14 => "ITF-14",
        BarcodeKind.Pharmacode => "Pharmacode",
        BarcodeKind.Gs1Code128 => "GS1-128 (UCC/EAN-128)",
        BarcodeKind.DataMatrix => "Datamatrix",
        BarcodeKind.Gs1DataMatrix => "GS1 Datamatrix",
        BarcodeKind.Gs1DataBar => "GS1 DataBar Omnidirectional",
        BarcodeKind.Gs1DataBarExpanded => "GS1 DataBar Expanded",
        BarcodeKind.Gs1DataBarExpandedStacked => "GS1 DataBar Expanded Stacked",
        BarcodeKind.Gs1DataBarStacked => "GS1 DataBar Stacked",
        BarcodeKind.Gs1DataBarStackedOmnidirectional => "GS1 DataBar Stacked Omnidirectional",
        BarcodeKind.Gs1DataBarLimited => "GS1 DataBar Limited",
        BarcodeKind.Gs1DataBarTruncated => "GS1 DataBar Truncated",
        BarcodeKind.Pdf417 => "PDF417",
        BarcodeKind.Interleaved2Of5 => "2/5 Interleaved",
        BarcodeKind.Codabar => "Codabar",
        BarcodeKind.Code93 => "Code93",
        _ => "Code128",
    };

    private static string? ToFrxExpression(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string expression = value.Trim();
        if (expression.StartsWith('[') && expression.EndsWith(']')) expression = expression[1..^1];
        return $"[{expression}]";
    }

    /// <summary>将计算表达式中的全部 Fields 引用恢复为 FastReport 数据源命名空间。</summary>
    private static string? ToFrxCalculatedExpression(string? value, string dataSourceName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return QualifyExpression(value.Trim(), dataSourceName);
    }
    /// <summary>
    /// 将内部 Fields 引用恢复为指定 FastReport 数据源命名空间。
    /// 复合过滤或计算表达式会逐个替换方括号字段，不能把整段表达式再次包进方括号。
    /// </summary>
    private static string? ToFrxDataExpression(string? value, string? dataSourceName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string expression = QualifyExpression(value.Trim(), dataSourceName);
        return expression.Contains('[') ? expression : $"[{expression.Trim('[', ']')}]";
    }

    /// <summary>只在代码区恢复字段名称；委托替换保留数据源名称中的美元符，不把名称当正则替换语法。</summary>
    private static string RestoreFieldReferences(string expression, string dataSourceName)
        => ReportTextExpressionParser.RewriteCode(expression, code => System.Text.RegularExpressions.Regex.Replace(code,
            @"\[Fields\.([^\[\]]+)\]", match => $"[{dataSourceName}.{match.Groups[1].Value}]",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));

    private static string FormatNumber(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static double ToFastReportUnits(double value) => value * 3.78;

    /// <summary>页数预算只接受非负整数，不能把非法值静默变成无限制。</summary>
    private static int ReadMaximumPages(XElement root)
    {
        string? value = GetString(root, "MaxPages");
        if (value is null) return 0;
        if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int maximum) || maximum < 0)
            throw new ReportTemplateSerializationException("Report.MaxPages必须是非负整数。");
        return maximum;
    }

    private static ReportDocument MapReport(XDocument document, ReportLoadOptions options, CancellationToken cancellationToken)
    {
        XElement root = document.Root ?? throw new ReportTemplateSerializationException("FRX 模板缺少根节点。");
        if (root.Name == "inherited")
            throw new ReportTemplateSerializationException("继承报表需要父模板。请在独立设计器中同时选择父子两个 FRX，或先使用 FrxInheritance.Expand 合并。");
        if (root.Name != "Report") throw new ReportTemplateSerializationException("FRX 模板根节点必须为 Report。");
        // 兼容只写 Printer 的旧模板。关闭保存或标志无效时，不使用文件中残留的队列名。
        string? savePrinter = GetString(root, "PrintSettings.SavePrinterWithReport")?.Trim();
        ReportDocument report = new()
        {
            Name = GetString(root, "ReportInfo.Name") ?? "FRX 导入报表",
            Author = NormalizeReference(GetString(root, "ReportInfo.Author")),
            PrintCopyNames = (string?)root.Attribute("PrintSettings.CopyNames"),
            DefaultPrinterName = savePrinter is null or "1" || string.Equals(savePrinter, "true", StringComparison.OrdinalIgnoreCase)
                ? GetString(root, "PrintSettings.Printer") : null,
            Description = NormalizeReference(GetString(root, "ReportInfo.Description")),
            Keywords = NormalizeReference(GetString(root, "ReportInfo.Keywords")),
            Creator = NormalizeReference(GetString(root, "ReportInfo.CreatorVersion")),
            MaxPages = ReadMaximumPages(root),
            DoublePass = GetBool(root, "DoublePass", false),
        };

        // 先确定完整参数路径，避免后续字段归一化把[父.子]误当数据源字段；业务图转换也复用明确前缀。
        foreach (XElement dictionary in root.Elements("Dictionary")) MapParameters(dictionary, report);
        NormalizeParameterReferences(root, report.Parameters, options);
        if (options.ConvertBusinessObjectHierarchy) new BusinessObjectConversion(root, options, cancellationToken).Apply();

        // 字典只属于 Report 的直接 Dictionary，不能扫描对话页或插件对象的同名后代。
        foreach (XElement dictionary in root.Elements("Dictionary"))
        {
            AuditDictionary(dictionary, options);
            MapConnections(dictionary, report);
            MapDataSources(dictionary, report);

            MapDataRelations(dictionary, report);
            MapTotals(dictionary, report);
        }
        document.AddAnnotation(report.DataSources.Select(source => source.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (XElement styles in root.Elements("Styles")) MapStyles(styles, report);
        report.ScriptCode = root.Element("ScriptText")?.Value ?? GetString(root, "ScriptText") ?? string.Empty;
        ProjectDetailToggle(root, report);
        ProjectGroupToggle(root, report.ScriptCode);
        ProjectTextRowStep(root, report.ScriptCode, options);
        report.StartReportEvent = GetString(root, "StartReportEvent") ?? string.Empty;
        report.FinishReportEvent = GetString(root, "FinishReportEvent") ?? string.Empty;
        string? references = GetString(root, "ReferencedAssemblies");
        if (!string.IsNullOrEmpty(references)) report.ReferencedAssemblies = references.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').ToList();

        foreach (XElement pageElement in root.Elements())
        {
            if (pageElement.Name == "ReportPage") report.Pages.Add(MapPage(pageElement, options));
            else if (pageElement.Name == "DialogPage") ReadDialog(pageElement, report, options);
            else if (pageElement.Name.LocalName is not ("Dictionary" or "Styles" or "ScriptText"))
                ReportUnsupported(pageElement, options, "FRX_ELEMENT_SKIPPED", "未支持该报表根级元素，元素及其子内容未进入模型。");
        }

        if (report.Pages.Count == 0)
        {
            report.Pages.Add(new ReportPage { Name = "Page1" });
        }

        return report;
    }

    private static ReportPage MapPage(XElement pageElement, ReportLoadOptions options)
    {
        ReportPage page = new()
        {
            Name = GetString(pageElement, "Name") ?? "Page1",
        };

        page.Settings.Width = GetDouble(pageElement, "PaperWidth", page.Settings.Width);
        page.Settings.Height = GetDouble(pageElement, "PaperHeight", page.Settings.Height);
        page.Settings.LeftMargin = GetDouble(pageElement, "LeftMargin", page.Settings.LeftMargin);
        page.Settings.RightMargin = GetDouble(pageElement, "RightMargin", page.Settings.RightMargin);
        page.Settings.TopMargin = GetDouble(pageElement, "TopMargin", page.Settings.TopMargin);
        page.Settings.BottomMargin = GetDouble(pageElement, "BottomMargin", page.Settings.BottomMargin);
        page.Settings.Orientation = GetBool(pageElement, "Landscape", false) ? PageOrientation.Landscape : PageOrientation.Portrait;
        ReadPageCommercialAttributes(pageElement, page);
        ReadPageColumns(page.Settings, pageElement);

        foreach (XElement bandElement in pageElement.Elements())
        {
            if (IsBandElement(bandElement)) MapBandTree(bandElement, page.Bands, null, null, null, options);
            else ReportUnsupported(bandElement, options, "FRX_ELEMENT_SKIPPED", "未支持页面中的非带元素，内容未进入模型。");
        }

        return page;
    }

    /// <summary>
    /// 按 FastReport 的嵌套 Band 结构深度优先展开到统一模型，并保留分组和主从关系。
    /// </summary>
    private static void MapBandTree(XElement bandElement, ICollection<ReportBand> target, string? groupHeaderName, string? parentDataBandName, string? parentBandName, ReportLoadOptions options)
    {
        ReportBand band = MapBand(bandElement, options);
        if (MapBandElementName(band.Kind) != bandElement.Name.LocalName)
            ReportUnsupported(bandElement, options, "FRX_BAND_FALLBACK", "未支持该带类型，暂按 DataBand 导入，分页和数据语义可能不同。");
        if (band.Kind == ReportBandKind.GroupFooter) band.GroupHeaderName = groupHeaderName;
        if (band.Kind is ReportBandKind.Data or ReportBandKind.DataHeader or ReportBandKind.DataFooter && !string.IsNullOrWhiteSpace(parentDataBandName)) band.ParentBandName = parentDataBandName;
        if (band.Kind == ReportBandKind.Child && !string.IsNullOrWhiteSpace(parentBandName)) band.ParentBandName = parentBandName;
        target.Add(band);

        string? nestedGroupName = band.Kind == ReportBandKind.GroupHeader ? band.Name : groupHeaderName;
        string? nestedDataName = band.Kind == ReportBandKind.Data ? band.Name : parentDataBandName;
        foreach (XElement childBand in bandElement.Elements().Where(IsBandElement))
        {
            MapBandTree(childBand, target, nestedGroupName, nestedDataName, band.Name, options);
        }
    }
    private static ReportBand MapBand(XElement bandElement, ReportLoadOptions options)
    {
        // 省略 Height 的组头、组尾按实际内容占高，只有横向分隔线的带不能额外占用默认的 20 毫米。
        bool groupBand = bandElement.Name.LocalName is "GroupHeaderBand" or "GroupFooterBand";
        ReportBand band = new()
        {
            Name = GetString(bandElement, "Name") ?? bandElement.Name.LocalName,
            Kind = MapBandKind(bandElement.Name.LocalName),
            Visible = GetBool(bandElement, "Visible", true),
            BeforePrintEvent = GetString(bandElement, "BeforePrintEvent") ?? string.Empty,
            Background = GetString(bandElement, "Fill") == "Texture" ? null : NormalizeColor(GetString(bandElement, "Fill.Color") ?? GetString(bandElement, "Fill"), null),
            TextureFill = ReadTexture(bandElement, "Fill"),
            EvenStyleName = NormalizeReference(GetString(bandElement, "EvenStyle")),
            BorderLines = ParseBorderLines(GetString(bandElement, "Border.Lines")),
            BorderColor = NormalizeColor(GetString(bandElement, "Border.Color"), "#000000") ?? "#000000",
            BorderWidth = ReadBorderWidth(bandElement, "Border.Width", 1),
            BorderStyle = ReadBorderStyle(bandElement, "Border.Style") ?? ReportBorderStyle.Solid,
            Height = FromFastReportUnits(GetDouble(bandElement, "Height", groupBand ? 0 : 75.6)),
            DataSourceName = NormalizeReference(GetString(bandElement, "DataSource")),
            RelationName = NormalizeReference(GetString(bandElement, "Relation")),
            FilterExpression = NormalizeLocalExpression(bandElement, GetString(bandElement, "Filter")),
            GroupExpression = NormalizeLocalExpression(bandElement, GetString(bandElement, "Condition")),
            OutlineExpression = NormalizeLocalExpression(bandElement, GetString(bandElement, "OutlineExpression")),
            KeepTogether = GetBool(bandElement, "KeepTogether", false),
            KeepWithData = GetBool(bandElement, "KeepWithData", false),
            RepeatOnEveryPage = GetBool(bandElement, "RepeatOnEveryPage", false),
            PageParity = ReadPageParity(bandElement),
            StartNewPage = GetBool(bandElement, "StartNewPage", false),
            ResetPageNumber = GetBool(bandElement, "ResetPageNumber", false),
            PrintOnBottom = GetBool(bandElement, "PrintOnBottom", false),
            CanBreak = GetBool(bandElement, "CanBreak", false),
            CanShrink = GetBool(bandElement, "CanShrink", false),
            MaxRows = Math.Max(0, GetNullableInt(bandElement, "MaxRows") ?? 0),
            RowCount = Math.Max(0, GetNullableInt(bandElement, "RowCount") ?? 0),
            PrintIfDataSourceEmpty = GetBool(bandElement, "PrintIfDatasourceEmpty", false),
            PrintIfDataBandEmpty = GetBool(bandElement, "PrintIfDatabandEmpty", false),
            KeepDetail = GetBool(bandElement, "KeepDetail", false),
            ColumnCount = Math.Max(1, GetNullableInt(bandElement, "Columns.Count") ?? 1),
            ColumnWidth = Math.Max(0, FromFastReportUnits(GetDouble(bandElement, "Columns.Width", 0))),
            ColumnLayout = Enum.TryParse(GetString(bandElement, "Columns.Layout"), true, out DataBandColumnLayout columnLayout) ? columnLayout : DataBandColumnLayout.AcrossThenDown,
        };

        ReadBandStructure(band, bandElement);
        // FRX 省略零高度的页眉、页脚。它们可能只是嵌套子带的挂接点，不能再占默认的二十毫米。
        if (band.Kind is ReportBandKind.PageHeader or ReportBandKind.PageFooter && bandElement.Attribute("Height") is null)
            band.Height = 0;
        XElement? sortCollection = bandElement.Elements().FirstOrDefault(element => element.Name.LocalName == "Sort" && element.HasElements);
        IEnumerable<XElement> sortElements = sortCollection?.Elements().Where(element => element.Name.LocalName == "Sort")
            ?? bandElement.Elements().Where(element => element.Name.LocalName == "Sort" && !element.HasElements && GetString(element, "Expression") is not null);
        foreach (XElement sortElement in sortElements)
        {
            string? expression = NormalizeLocalExpression(sortElement, GetString(sortElement, "Expression"));
            if (string.IsNullOrWhiteSpace(expression)) continue;
            band.Sorts.Add(new ReportSortDefinition
            {
                Expression = expression,
                Direction = GetBool(sortElement, "Descending", false) ? ReportSortDirection.Descending : ReportSortDirection.Ascending,
            });
        }
        foreach (XElement componentElement in bandElement.Elements())
        {
            // 嵌套带由 MapBandTree 处理，Sort 是带配置，不能误报为未知可视对象。
            if (IsBandElement(componentElement) || componentElement.Name.LocalName == "Sort") continue;
            ReportComponent? component = MapComponent(componentElement, options);

            if (component is not null)
            {
                band.Components.Add(component);
            }
        }

        // 统一模型将跳转锚点保存在组件上。数据带的书签附到最靠上的常显组件，
        // 让每条记录在最终落页上各自登记，已有组件书签不被覆盖。
        if (band.Kind == ReportBandKind.Data && NormalizeLocalExpression(bandElement, GetString(bandElement, "Bookmark")) is { } bookmark)
        {
            var anchor = band.Components.Where(item => item.IsVisible && item.Printable
                && string.IsNullOrWhiteSpace(item.VisibleExpression) && string.IsNullOrWhiteSpace(item.PrintableExpression)
                && string.IsNullOrWhiteSpace(item.Bookmark)).MinBy(item => item.Top);
            if (anchor is not null) anchor.Bookmark = bookmark;
            else ReportUnsupported(bandElement, options, "FRX_BAND_BOOKMARK_NO_ANCHOR", "数据带缺少可承载书签的常显组件，未覆盖已有书签。");
        }

        return band;
    }

    private static ReportComponent? MapComponent(XElement componentElement, ReportLoadOptions options)
    {
        return componentElement.Name.LocalName switch
        {
            "TextObject" or "CellularTextObject" => MapText(componentElement, options),
            "ZipCodeObject" => MapZipCode(componentElement),
            "PictureObject" => ReadFrxPicture(componentElement, options),
            "SVGObject" => ReadEmbeddedSvg(componentElement, options),
            "TableObject" => MapTable(componentElement, options),
            "BarcodeObject" => MapBarcode(componentElement, options),
            "MapObject" => ReadMapObject(componentElement, options),
            nameof(DigitalSignatureObject) => MapDigitalSignature(componentElement),
            "MSChartObject" or "ChartObject" or "SparklineObject" => MapChart(componentElement),
            "MatrixObject" => MapMatrix(componentElement, options),
            "AdvMatrixObject" => MapAdvancedMatrix(componentElement, options),
            "MatrixSortButton" when IsAdvancedSortButton(componentElement) => MapAdvancedSortButton(componentElement),
            "GaugeObject" or "RadialGauge" or "LinearGauge" or "SimpleGauge" or "SimpleProgressGauge" => MapGauge(componentElement),
            "RFIDLabel" => MapRfid(componentElement),
            "ShapeObject" or "PolyLineObject" or "PolylineObject" or "PolygonObject" => MapShape(componentElement),
            "LineObject" => MapLine(componentElement),
            "CheckBoxObject" => MapCheckBox(componentElement),
            "RichObject" => MapRichText(componentElement),
            "SubreportObject" => MapSubreport(componentElement),
            "ContainerObject" => MapContainer(componentElement, options),
            _ => SkipUnsupportedComponent(componentElement, options),
        };
    }

    /// <summary>导入 FastReport ZipCodeObject，保留静态文本、绑定表达式及全部邮编段参数。</summary>
    private static ZipCodeObject MapZipCode(XElement element)
    {
        string rawText = GetString(element, "Text") ?? string.Empty;
        string? explicitExpression = GetString(element, "Expression") ?? GetString(element, "DataColumn");
        bool pureTextExpression = IsPureExpression(rawText, "[,]");
        ZipCodeObject zipCode = new()
        {
            Text = pureTextExpression ? string.Empty : rawText,
            Expression = NormalizeLocalExpression(element, explicitExpression) ?? (pureTextExpression ? NormalizeLocalExpression(element, rawText) : string.Empty),
            SegmentCount = Math.Clamp((int)Math.Round(GetDouble(element, "SegmentCount", 6)), 1, 64),
            SegmentWidth = Math.Max(.5, FromFastReportUnits(GetDouble(element, "SegmentWidth", 18.9))),
            SegmentHeight = Math.Max(1, FromFastReportUnits(GetDouble(element, "SegmentHeight", 37.8))),
            Spacing = Math.Max(.5, FromFastReportUnits(GetDouble(element, "Spacing", 34.02))),
            ShowGrid = GetBool(element, "ShowGrid", true),
            ShowMarkers = GetBool(element, "ShowMarkers", true),
        };
        ApplyCommonProperties(zipCode, element, "ZipCodeObject", 204.12, 37.8);
        MapScriptEvents(element, zipCode);
        return zipCode;
    }

    /// <summary>签名框只保存名称、坐标和通用显示条件。模板不能指定签名证书。</summary>
    private static DigitalSignatureObject MapDigitalSignature(XElement element)
    {
        var field = new DigitalSignatureObject();
        ApplyCommonProperties(field, element, nameof(DigitalSignatureObject), 189, 56.7);
        MapScriptEvents(element, field);
        return field;
    }

    /// <summary>导入 ContainerObject，并保留子对象的相对坐标与嵌套层级。</summary>
    private static ContainerObject MapContainer(XElement element, ReportLoadOptions options)
    {
        ContainerObject container = new();
        ApplyCommonProperties(container, element, "ContainerObject", 151.2, 75.6);
        foreach (XElement childElement in element.Elements())
        {
            ReportComponent? child = MapComponent(childElement, options);
            if (child is not null) container.Components.Add(child);
        }
        // BeforeLayout/AfterLayout 是 FastReport ContainerObject 专有事件，不能作为所有组件的通用事件导入。
        MapScriptEvents(element, container, "BeforeLayout", "AfterLayout");
        return container;
    }

    private static TextObject MapText(XElement element, ReportLoadOptions options)
    {
        string rawText = GetString(element, "Text") ?? string.Empty;
        string brackets = NormalizeBrackets(GetString(element, "Brackets"));
        bool allowExpressions = GetBool(element, "AllowExpressions", true);
        bool isPureExpression = allowExpressions && IsPureExpression(rawText, brackets);
        TextObject text = element.Name.LocalName == "CellularTextObject" ? new CellularTextObject() : new TextObject();
        text.Name = GetString(element, "Name") ?? element.Name.LocalName;
        text.Left = FromFastReportUnits(GetDouble(element, "Left", 0));
        text.Top = FromFastReportUnits(GetDouble(element, "Top", 0));
        text.Width = FromFastReportUnits(GetDouble(element, "Width", 75.6));
        text.Height = FromFastReportUnits(GetDouble(element, "Height", 18.9));
        text.Text = isPureExpression ? string.Empty : allowExpressions ? NormalizeInlineExpressions(rawText, brackets, element) ?? string.Empty : rawText;
        text.Expression = isPureExpression ? NormalizeBracketExpression(rawText, brackets, element) : NormalizeExpression(GetString(element, "DataColumn"), element);
        text.HorizontalAlignment = MapHorizontalAlignment(GetString(element, "HorzAlign"));
        text.VerticalAlignment = MapVerticalAlignment(GetString(element, "VertAlign"));
        text.WordWrap = GetBool(element, "WordWrap", true);
        text.HtmlTags = element.Name.LocalName == "TextObject"
            && string.Equals(GetString(element, "TextRenderType"), "HtmlTags", StringComparison.OrdinalIgnoreCase);
        if (text is not CellularTextObject) text.Padding = ParseTextPadding(element);
        text.AutoWidth = GetBool(element, "AutoWidth", false);
        text.AllowExpressions = allowExpressions;
        text.Editable = GetBool(element, "Editable", false);
        text.Brackets = brackets;
        text.HideZeros = GetBool(element, "HideZeros", false);
        text.HideValue = GetString(element, "HideValue") ?? string.Empty;
        text.NullValue = GetString(element, "NullValue") ?? string.Empty;
        text.Angle = GetDouble(element, "Angle", 0);
        text.Trimming = Enum.TryParse(GetString(element, "Trimming"), true, out TextTrimming trimming) ? trimming : TextTrimming.None;
        text.AutoShrink = Enum.TryParse(GetString(element, "AutoShrink"), true, out TextAutoShrinkMode autoShrink) ? autoShrink : TextAutoShrinkMode.None;
        text.AutoShrinkMinSize = Math.Max(1, GetDouble(element, "AutoShrinkMinSize", 6));
        ReadTextLineHeight(text, element);
        text.Duplicates = Enum.TryParse(GetString(element, "Duplicates"), true, out TextDuplicateMode duplicates) ? duplicates : TextDuplicateMode.Show;
        text.FormatString = ReadExcelFormat(element);
        DiagnoseNativeFormat(element, options, "FRX_TEXT_FORMAT_UNSUPPORTED");
        text.NumberFormat = ReadNumberFormat(element);
        text.ValueFormat = ReadValueFormat(element);
        text.AdditionalFormats = ReadAdditionalFormats(element);
        text.CanGrow = GetBool(element, "CanGrow", false);
        text.CanShrink = GetBool(element, "CanShrink", false);
        text.StyleName = NormalizeReference(GetString(element, "Style"));
        if (text is CellularTextObject cellular)
        {
            cellular.CellBorderStyle = ReadBorderStyle(element, "Border.Style") ?? ReportBorderStyle.Solid;
            cellular.CellWidth = Math.Max(0, FromFastReportUnits(GetDouble(element, "CellWidth", 0)));
            cellular.CellHeight = Math.Max(0, FromFastReportUnits(GetDouble(element, "CellHeight", 0)));
            cellular.HorizontalSpacing = Math.Max(0, FromFastReportUnits(GetDouble(element, "HorzSpacing", 0)));
            cellular.VerticalSpacing = Math.Max(0, FromFastReportUnits(GetDouble(element, "VertSpacing", 0)));
        }
        ApplyCommonProperties(text, element, element.Name.LocalName, 75.6, 18.9);
        DiagnoseHighlights(element, options, true, "FRX_TEXT_HIGHLIGHT_UNSUPPORTED");
        text.ConditionalFormats = ReadHighlights(element);
        ReadTextRowStyle(element, text);
        MapScriptEvents(element, text, "AfterData");
        return text;
    }
    private static PictureObject MapPicture(XElement element)
    {
        PictureObject picture = new()
        {
            Source = GetString(element, "ImageLocation") ?? NormalizeLocalExpression(element, GetString(element, "DataColumn")) ?? string.Empty,
            SourceKind = string.IsNullOrWhiteSpace(GetString(element, "DataColumn")) ? PictureSourceKind.Path : PictureSourceKind.DataField,
            ImageSourceExpression = NormalizeLocalExpression(element, GetString(element, "ImageSourceExpression")) ?? string.Empty,
            SizeMode = MapPictureSizeMode(element),
            ImageAlign = Enum.TryParse(GetString(element, "ImageAlign"), true, out PictureImageAlign imageAlign) ? imageAlign : PictureImageAlign.None,
            Shape = Enum.TryParse(GetString(element, "Shape"), true, out PictureShape pictureShape) ? pictureShape : PictureShape.Rectangle,
            MaxWidth = Math.Max(0, FromFastReportUnits(GetDouble(element, "MaxWidth", 0))),
            MaxHeight = Math.Max(0, FromFastReportUnits(GetDouble(element, "MaxHeight", 0))),
            ShowErrorImage = GetBool(element, "ShowErrorImage", false),
            TransparentColor = NormalizeColor(GetString(element, "TransparentColor"), null),
            Angle = (int)GetDouble(element, "Angle", 0),
            Grayscale = GetBool(element, "Grayscale", false),
            Transparency = Math.Clamp(GetDouble(element, "Transparency", 0), 0, 1),
            Tile = GetBool(element, "Tile", false),
            Padding = ParsePicturePadding(GetString(element, "Padding")),
        };
        ApplyCommonProperties(picture, element, "PictureObject", 75.6, 75.6);
        // 原生数据列图片和通过打印前事件填充的空框均默认等比缩放，显式指定 Normal 时才保留像素原尺寸。
        bool dynamicImage = picture.SourceKind == PictureSourceKind.DataField
            || picture.Source.Length == 0 && picture.ImageSourceExpression.Length == 0
                && !string.IsNullOrWhiteSpace(GetString(element, "BeforePrintEvent"));
        if (dynamicImage
            && element.Attribute("SizeMode") is null && element.Attribute("ArtsReport.SizeMode") is null
            && element.Attribute("Stretch") is null)
            picture.SizeMode = PictureSizeMode.Contain;
        // CenterImage 保持原尺寸居中，Zoom 等比居中。指定 ImageAlign 时以对象自己的锚点为准。
        if (element.Attribute("ImageAlign") is null &&
            (picture.SizeMode == PictureSizeMode.Contain || GetString(element, "SizeMode") == "CenterImage"))
            picture.ImageAlign = PictureImageAlign.Center_Center;
        MapScriptEvents(element, picture, "AfterData");
        return picture;
    }
    private static TableObject MapTable(XElement element, ReportLoadOptions options)
    {
        AuditTableCapabilities(element, options);
        TableObject table = new()
        {
            Name = GetString(element, "Name") ?? "TableObject",
            Left = FromFastReportUnits(GetDouble(element, "Left", 0)),
            Top = FromFastReportUnits(GetDouble(element, "Top", 0)),
            Width = FromFastReportUnits(GetDouble(element, "Width", 151.2)),
            Height = FromFastReportUnits(GetDouble(element, "Height", 37.8)),
            RepeatHeader = GetBool(element, "RepeatHeaders", element.Attribute("FixedRows") is not null || element.Attribute("FixedColumns") is not null),
            RepeatRowHeaders = GetBool(element, "RepeatRowHeaders", false),
            RepeatColumnHeaders = GetBool(element, "RepeatColumnHeaders", false),
            HeaderRowCount = ReadTableHeaderRowCount(element),
            HeaderColumnCount = ReadTableHeaderColumnCount(element),
            HorizontalPagination = GetBool(element, "ArtsReport.HorizontalPagination", true),
            PageOrder = ReadTablePageOrder(element),
            WrappedGap = FromFastReportUnits(GetDouble(element, "WrappedGap", 0)),
            CanGrow = GetBool(element, "CanGrow", false),
            CanShrink = GetBool(element, "CanShrink", false),
            StyleName = NormalizeReference(GetString(element, "Style")),
        };

        foreach (XElement columnElement in element.Elements("TableColumn"))
        {
            table.Columns.Add(new TableColumn
            {
                Name = NormalizeReference(GetString(columnElement, "Name")),
                Width = Math.Max(0, FromFastReportUnits(GetDouble(columnElement, "Width", 0))),
                AutoSize = GetBool(columnElement, "AutoSize", false),
                PageBreak = ReadTablePageBreak(columnElement),
                KeepColumns = ReadTableKeepCount(columnElement, "KeepColumns"),
                MinWidth = FromFastReportUnits(GetDouble(columnElement, "MinWidth", 0)),
                MaxWidth = GetBool(columnElement, "ArtsReport.UnlimitedColumnWidth", false) ? null
                    : FromFastReportUnits(GetDouble(columnElement, "MaxWidth", 5000)),
            });
        }

        foreach (XElement rowElement in element.Elements("TableRow"))
        {
            table.Rows.Add(MapTableRow(rowElement, options.RestoreNativeCellPadding, options));
        }

        NormalizePhysicalTableRows(table, element);
        ApplyCommonProperties(table, element, "TableObject", 151.2, 37.8);
        // 原生CanBreak控制自动纵向分页，不是RowSpan原子意图；产品旧导出通过已有标记识别迁移。
        bool hasSplitMarker = element.Attribute("ArtsReport.SplitRowSpans") is not null;
        bool legacyCanBreak = !hasSplitMarker && (options.UseLegacyTableCanBreak || element.Attribute("ArtsReport.HorizontalPagination") is not null);
        table.VerticalPagination = legacyCanBreak || GetBool(element, "CanBreak", true);
        table.CanBreak = hasSplitMarker ? GetBool(element, "ArtsReport.SplitRowSpans", true)
            : legacyCanBreak ? GetBool(element, "CanBreak", true) : true;
        MapScriptEvents(element, table, "ManualBuild");
        // 动态列按设计宽度重复，缺省列的实际宽度应由剩余空间确定，避免另存时被通用均分策略改写。
        if (element.Attribute("ManualBuildEvent") is not null && table.Columns.Count(column => column.Width == 0) is > 0 and var missing)
        {
            double fallback = (table.Width - table.Columns.Sum(column => column.Width)) / missing;
            if (fallback > 0)
                foreach (var column in table.Columns.Where(column => column.Width == 0)) column.Width = fallback;
        }
        return table;
    }

    private static TableRow MapTableRow(XElement rowElement, bool restoreNativeCellPadding = false, ReportLoadOptions? tableOptions = null)
    {
        TableRow row = new()
        {
            Name = NormalizeReference(GetString(rowElement, "Name")),
            Height = FromFastReportUnits(GetDouble(rowElement, "Height", 18.9)),
            AutoSize = GetBool(rowElement, "AutoSize", false),
            PageBreak = ReadTablePageBreak(rowElement),
            KeepRows = ReadTableKeepCount(rowElement, "KeepRows"),
            MinHeight = FromFastReportUnits(GetDouble(rowElement, "MinHeight", 0)),
            MaxHeight = GetBool(rowElement, "ArtsReport.UnlimitedRowHeight", false) ? null
                : FromFastReportUnits(GetDouble(rowElement, "MaxHeight", 1000)),
        };

        foreach (XElement cellElement in rowElement.Elements("TableCell"))
        {
            // 矩阵原型走独立能力检查，仅普通表格加载内嵌对象并应用对应的导入策略。
            if (tableOptions is not null)
            {
                DiagnoseTableCellHighlights(cellElement, tableOptions);
                DiagnoseNativeFormat(cellElement, tableOptions, "FRX_TABLE_FORMAT_UNSUPPORTED");
            }
            string? font = GetString(cellElement, "Font");
            bool allowExpressions = GetBool(cellElement, "AllowExpressions", true);
            row.Cells.Add(new TableCell
            {
                Name = NormalizeReference(GetString(cellElement, "Name")),
                Components = tableOptions is null ? [] : MapTableCellComponents(cellElement, tableOptions),
                BorderSides = ReadTableCellBorderSides(cellElement),
                BorderStyle = ReadBorderStyle(cellElement, "Border.Style"),
                AllowExpressions = allowExpressions,
                WordWrap = GetBool(cellElement, "WordWrap", true),
                CanBreak = GetBool(cellElement, "CanBreak", true),
                Padding = ParseCellPadding(cellElement, restoreNativeCellPadding),
                Text = !allowExpressions ? GetString(cellElement, "Text") ?? string.Empty
                    : IsPureExpression(GetString(cellElement, "Text")) ? string.Empty : NormalizeInlineExpressions(GetString(cellElement, "Text"), owner: cellElement) ?? string.Empty,
                Expression = allowExpressions && IsPureExpression(GetString(cellElement, "Text")) ? NormalizeExpression(GetString(cellElement, "Text"), cellElement) : null,
                ColumnSpan = (int)GetDouble(cellElement, "ColSpan", 1),
                RowSpan = (int)GetDouble(cellElement, "RowSpan", 1),
                FontFamily = string.IsNullOrWhiteSpace(font) ? null : font.Split(',').FirstOrDefault()?.Trim(),
                FontSize = string.IsNullOrWhiteSpace(font) ? null : ParseFontSize(font, 10),
                Bold = string.IsNullOrWhiteSpace(font) ? null : font.Contains("Bold", StringComparison.OrdinalIgnoreCase),
                Italic = string.IsNullOrWhiteSpace(font) ? null : font.Contains("Italic", StringComparison.OrdinalIgnoreCase),
                Foreground = NormalizeColor(GetString(cellElement, "TextFill") ?? GetString(cellElement, "TextFill.Color"), null),
                Background = NormalizeColor(GetString(cellElement, "Fill") ?? GetString(cellElement, "Fill.Color"), null),
                FormatString = ReadExcelFormat(cellElement),
                NumberFormat = ReadNumberFormat(cellElement),
                ValueFormat = ReadValueFormat(cellElement),
                AdditionalFormats = ReadAdditionalFormats(cellElement),
                ConditionalFormats = ReadHighlights(cellElement),
                HorizontalAlignment = MapHorizontalAlignment(GetString(cellElement, "HorzAlign")),
                VerticalAlignment = MapVerticalAlignment(GetString(cellElement, "VertAlign")),
                BorderLines = GetString(cellElement, "Border.Lines") is null ? (tableOptions?.RestoreNativeWebDefaults == true ? ReportBorderLines.None : null) : ParseBorderLines(GetString(cellElement, "Border.Lines")),
                BorderColor = NormalizeColor(GetString(cellElement, "Border.Color"), null),
                BorderWidth = GetString(cellElement, "Border.Width") is null ? null : Math.Max(0, GetDouble(cellElement, "Border.Width", 1)),
            });
        }

        return row;
    }

    private static BarcodeObject MapBarcode(XElement element, ReportLoadOptions? options = null)
    {
        string text = GetString(element, "Text") ?? string.Empty;
        string? explicitExpression = NormalizeExpression(GetString(element, "Expression"), element);
        bool textIsExpression = explicitExpression is null && IsPureExpression(text);
        BarcodeObject barcode = new()
        {
            Value = textIsExpression ? string.Empty : text,
            Expression = explicitExpression ?? NormalizeExpression(textIsExpression ? text : GetString(element, "DataColumn"), element),
            Kind = MapBarcodeKind(GetString(element, "Barcode")),
            ShowText = GetBool(element, "ShowText", true),
        };
        ApplyCommonProperties(barcode, element, "BarcodeObject", 151.2, 56.7);
        bool native = options?.RestoreNativeWebDefaults == true;
        barcode.Angle = (int)GetDouble(element, "Angle", 0);
        barcode.ExtendedPharmacode = GetBool(element, "ArtsReport.ExtendedPharmacode", false);
        barcode.RecalculateCheckDigit = GetBool(element, "ArtsReport.RecalculateCheckDigit", false);
        if (native)
        {
            // 缺省值只作用于原件没有指定内容的静态条码。空字符串、表达式和数据列不得回退为示例数字。
            if (element.Attribute("Barcode") is null) barcode.Kind = BarcodeKind.Code39;
            if (element.Attribute("Text") is null && element.Attribute("DataColumn") is null && element.Attribute("Expression") is null)
            {
                barcode.Value = barcode.Kind switch
                {
                    BarcodeKind.Supplement2 => "12", BarcodeKind.Supplement5 => "12345",
                    _ => "12345678",
                };
                if (barcode.Kind == BarcodeKind.Pharmacode) barcode.ExtendedPharmacode = true;
            }
            if (barcode.Kind is BarcodeKind.Ean8 or BarcodeKind.Ean13 or BarcodeKind.UpcA or BarcodeKind.UpcE0 or BarcodeKind.UpcE1 or BarcodeKind.Itf14)
                barcode.RecalculateCheckDigit = GetBool(element, "Barcode.CalcCheckSum", true);
        }
        // 原生条码色优先于旧TextFill扩展；缺失或不可解析的值保留旧内联/样式回退。
        barcode.Foreground = NormalizeBarcodeColor(GetString(element, "Barcode.Color"), barcode.Foreground);
        barcode.Code39CalculateChecksum = ReadCode39Checksum(element, barcode.Kind);
        barcode.Code39WideBarRatio = ReadCode39Ratio(element, barcode.Kind);
        barcode.Code39Trim = ReadCode39Trim(element, barcode.Kind);
        barcode.QrErrorCorrection = ReadQrCorrection(element, barcode.Kind);
        ReadTwoDimensionalOptions(element, barcode);
        return barcode;
    }

    private static ChartObject MapChart(XElement element)
    {
        XElement[] seriesElements = GetChartSeriesElements(element).ToArray();
        XElement[] nativeSeries = ReadChartStyles(element);
        XElement? firstSeries = seriesElements.FirstOrDefault();
        var nativeTitle = firstSeries?.Attribute("PieExplode") is null ? null :
            nativeSeries.FirstOrDefault()?.Parent?.Parent?.Element("Titles")?.Elements("Title")
                .FirstOrDefault(title => GetBool(title, "Visible", true))?.Attribute("Text")?.Value;
        ChartObject chart = new()
        {
            Title = GetString(element, "Title") ?? nativeTitle ?? GetString(element, "Name") ?? "图表",
            Kind = MapChartKind(GetString(element, "ChartType") ?? GetString(element, "SeriesType") ?? (firstSeries is null ? null : GetString(firstSeries, "SeriesType") ?? GetString(firstSeries, "ChartType")) ?? (string?)nativeSeries.FirstOrDefault()?.Attribute("ChartType")),
            DataSourceName = NormalizeReference(GetString(element, "DataSource") ?? (firstSeries is null ? null : GetString(firstSeries, "DataSource"))),
            FilterExpression = NormalizeLocalExpression(element, GetString(element, "Filter")),
            CategoryExpression = NormalizeChartField(element, GetString(element, "CategoryExpression") ?? GetString(element, "Label") ?? GetSeriesCategoryExpression(firstSeries)),
            ValueExpression = NormalizeLocalExpression(element, GetString(element, "ValueExpression") ?? GetString(element, "Value")),
            ShowLegend = GetBool(element, "ShowLegend", GetBool(element, "Legend.Visible", true)),
            LegendPosition = MapLegendPosition(GetString(element, "Legend.Position") ?? GetString(element, "LegendPosition")),
            CategoryAxisTitle = GetString(element, "CategoryAxis.Title") ?? GetString(element, "XAxis.Title"),
            ValueAxisTitle = GetString(element, "ValueAxis.Title") ?? GetString(element, "YAxis.Title"),
            ShowMajorGridLines = GetBool(element, "ValueAxis.ShowGridLines", GetBool(element, "YAxis.ShowGridLines", true)),
            ShowMinorGridLines = GetBool(element, "ValueAxis.ShowMinorGridLines", GetBool(element, "YAxis.ShowMinorGridLines", false)),
            ValueAxisMinimum = GetNullableDouble(element, "ValueAxis.Minimum") ?? GetNullableDouble(element, "YAxis.Minimum"),
            ValueAxisMaximum = GetNullableDouble(element, "ValueAxis.Maximum") ?? GetNullableDouble(element, "YAxis.Maximum"),
            ValueAxisMajorUnit = GetNullableDouble(element, "ValueAxis.MajorUnit") ?? GetNullableDouble(element, "YAxis.Interval"),
            ValueAxisMinorUnit = GetNullableDouble(element, "ValueAxis.MinorUnit") ?? GetNullableDouble(element, "YAxis.MinorInterval"),
            ValueAxisNumberFormat = GetString(element, "ValueAxis.NumberFormat") ?? GetString(element, "YAxis.LabelFormat"),
        };
        foreach (XElement seriesElement in seriesElements)
        {
            string? expression = NormalizeChartField(seriesElement, GetSeriesValueExpression(seriesElement));
            if (string.IsNullOrWhiteSpace(expression) && seriesElement.Attribute("StaticPoints") is null) continue;
            var appearance = nativeSeries.ElementAtOrDefault(chart.Series.Count);
            ChartSeriesDefinition definition = new()
            {
                Name = GetString(seriesElement, "Name") ?? GetString(seriesElement, "LegendText") ?? GetString(seriesElement, "Title") ?? $"系列 {chart.Series.Count + 1}",
                Kind = MapOptionalChartKind(GetString(seriesElement, "SeriesType") ?? GetString(seriesElement, "ChartType") ?? (string?)appearance?.Attribute("ChartType")),
                ValueExpression = expression ?? string.Empty,
                DataSourceName = NormalizeReference(GetString(seriesElement, "DataSource")),
                CategoryExpression = NormalizeChartField(seriesElement, GetSeriesCategoryExpression(seriesElement)),
                Color = NormalizeColor(GetString(seriesElement, "Color") ?? GetString(seriesElement, "BorderColor"), null),
                MarkerStyle = NormalizeReference(GetString(seriesElement, "MarkerStyle") ?? (string?)appearance?.Attribute("MarkerStyle")),
                FrxOptions = seriesElement.Attributes()
                    .Where(attribute => !attribute.IsNamespaceDeclaration && !KnownChartSeriesAttributes.Contains(attribute.Name.LocalName))
                    .ToDictionary(attribute => attribute.Name.LocalName, attribute => attribute.Value, StringComparer.OrdinalIgnoreCase),
            };
            ReadBoundChartStyle(chart, element, definition, appearance);
            chart.Series.Add(definition);
        }
        if (chart.Series.Count == 0 && string.IsNullOrWhiteSpace(chart.DataSourceName) &&
            string.IsNullOrWhiteSpace(chart.ValueExpression) && string.IsNullOrWhiteSpace(chart.CategoryExpression)
            && seriesElements.All(item => item.Attribute("DataSource") is null && GetSeriesValueExpression(item) is null))
            ReadStaticChartSeries(chart, element, nativeSeries);
        if (element.Name == "SparklineObject")
        {
            chart.Kind = ChartKind.Line;
            chart.Title = string.Empty;
            chart.ShowLegend = chart.ShowMajorGridLines = chart.ShowMinorGridLines = false;
        }
        ApplyCommonProperties(chart, element, "ChartObject", 302.4, 151.2);
        return chart;
    }

    /// <summary>枚举直接系列及 SeriesData、ChartSeries 等容器中的真实 FastReport 系列节点。</summary>
    private static IEnumerable<XElement> GetChartSeriesElements(XElement chart)
    {
        return chart.Descendants().Where(item => item.Name.LocalName is "Series" or "MSChartSeries" or "ChartSeries" ||
            item.Name.LocalName == "SeriesData" && item.Attributes().Any(attribute => attribute.Name.LocalName is "Value" or "ValueColumn" or "YValue"));
    }

    /// <summary>按 FastReport 不同版本使用的属性优先级提取系列数值绑定。</summary>
    private static string? GetSeriesValueExpression(XElement? series)
    {
        return series is null ? null : GetString(series, "ValueExpression") ?? GetString(series, "Value") ?? GetString(series, "ValueColumn") ??
            GetString(series, "YValue") ?? GetString(series, "YValue1") ?? GetString(series, "DataColumn");
    }

    /// <summary>提取系列分类或 X 轴绑定，供未在图表根节点声明分类的模板回退。</summary>
    private static string? GetSeriesCategoryExpression(XElement? series)
    {
        return series is null ? null : GetString(series, "CategoryExpression") ?? GetString(series, "Label") ?? GetString(series, "Argument") ??
            GetString(series, "ArgumentColumn") ?? GetString(series, "XValue") ?? GetString(series, "XValue1");
    }
    /// <summary>统一读取历史扁平节点与商业Matrix描述符集合；原生表格模板未完整恢复时返回可定位诊断。</summary>
    private static MatrixObject MapMatrix(XElement element, ReportLoadOptions options)
    {
        element = ProjectMatrixCellActions(element);
        XElement[] rows = GetMatrixDescriptors(element, "MatrixRow", "MatrixRows", "Header");
        XElement[] columns = GetMatrixDescriptors(element, "MatrixColumn", "MatrixColumns", "Header");
        XElement[] cells = GetMatrixDescriptors(element, "MatrixCell", "MatrixCells", "Cell");
        ResolveNativeSingleAxis(element, ref rows, ref columns);
        MatrixObject matrix = new()
        {
            Title = GetString(element, "ArtsReport.MatrixTitle"),
            SteppedRows = GetBool(element, "ArtsReport.SteppedRows", false),
            ShowChildMonthNames = GetBool(element, "ArtsReport.ShowChildMonthNames", false),
            ColumnComparisons = element.Elements("ArtsReport.ColumnComparison").Select(ReadMatrixComparison).ToList(),
            Advanced = element.Element("ArtsReport.Advanced") is { } advanced ? ReadAdvancedOptions(advanced) : null,
            MeasuresSideBySide = GetBool(element, "CellsSideBySide", false),
            MeasureHeaderText = GetString(element, "ArtsReport.MeasureHeaderText") ?? "指标",
            MeasureHeaderSize = element.Element("ArtsReport.MeasureHeaderSize") is { } size ? ReadMatrixSize(size, false) : null,
            DataSourceName = NormalizeReference(GetString(element, "DataSource")),
            FilterExpression = NormalizeLocalExpression(element, GetString(element, "Filter")),
            RowExpression = NormalizeLocalExpression(element, GetString(element, "RowExpression") ?? rows.Select(item => GetString(item, "Expression")).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))),
            ColumnExpression = NormalizeLocalExpression(element, GetString(element, "ColumnExpression") ?? columns.Select(item => GetString(item, "Expression")).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))),
            ValueExpression = NormalizeLocalExpression(element, GetString(element, "ValueExpression") ?? cells.Select(item => GetString(item, "Expression")).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))),
            AggregateKind = MapAggregateKind(GetString(element, "AggregateFunction") ?? cells.FirstOrDefault()?.Attribute("Function")?.Value ?? cells.FirstOrDefault()?.Attribute("AggregateFunction")?.Value),
            ValueFormat = GetString(element, "ArtsReport.ValueFormat"),
            ExcelNumberFormat = GetString(element, "ArtsReport.ExcelNumberFormat"),
            RowHeaderMinWidth = GetDouble(element, "ArtsReport.RowHeaderMinWidth", 0),
            DataColumnMinWidth = GetDouble(element, "ArtsReport.DataColumnMinWidth", 0),
            // 原生固定宽度的矩阵应按展开后的明细列切成多张纸；显式的项目设置优先。
            HorizontalPagination = GetBool(element, "ArtsReport.HorizontalPagination", HasMeasuredMatrixTextGrid(element) ||
                !GetBool(element, "AutoSize", true) && element.Element("TableColumn") != null),
            AutoSize = GetBool(element, "ArtsReport.AutoSize", rows.FirstOrDefault()?.Name.LocalName == "Header" && GetBool(element, "AutoSize", true)),
            MergeRowHeaders = GetBool(element, "ArtsReport.MergeRowHeaders", false),
            ShowRowTotals = GetBool(element, "ShowRowTotal", true),
            ShowColumnTotals = GetBool(element, "ShowColumnTotal", true),
            ShowSubtotals = GetBool(element, "ShowSubtotal", false),
            SubtotalText = GetString(element, "SubtotalText") ?? "小计",
            ShowColumnSubtotals = GetBool(element, "ShowColumnSubtotal", false),
            ColumnSubtotalText = GetString(element, "ColumnSubtotalText") ?? "小计",
        };
        matrix.RowDimensions = rows.Select(MapMatrixDimension).Where(dimension => !string.IsNullOrWhiteSpace(dimension.Expression)).ToList();
        matrix.ColumnDimensions = columns.Select(MapMatrixDimension).Where(dimension => !string.IsNullOrWhiteSpace(dimension.Expression)).ToList();
        ReadMatrixCellActions(element, matrix, options);
        if (element.Element("ArtsReport.RowMeasures") is { } measures)
            matrix.RowMeasures = ReadMatrixRowMeasures(measures, options);
        ApplyNativeMatrixTotals(matrix, element, rows, columns, options);
        DiagnoseNativeMatrixValues(element, cells, options);
        XElement grid = ProjectNativeMatrixGrid(ResolveNativeMatrixDefaultHeights(element), matrix, cells, options);
        if (cells.Length > 1 && matrix.RowMeasures.Count != cells.Length)
            ReportUnsupported(cells[1], options, "FRX_MATRIX_MULTIPLE_MEASURES_UNSUPPORTED", "多指标Matrix暂只映射首个指标，请保留原模板；其余指标及排列方式不能恢复。");
        matrix.ColumnSizes = ReadMatrixColumnSizes(grid, rows, columns);
        matrix.Appearance = ReadMatrixAppearance(grid, rows, columns, options.RestoreNativeCellPadding);
        if (matrix.Title is { Length: > 0 } && matrix.Appearance is not null && GetBool(element, "ShowTitle", false)
            && element.Element("TableRow")?.Elements("TableCell").Skip(1).Any() == true)
            matrix.Appearance.Title = ReadMatrixTitleAppearance(element, options);
        bool nativeRowHeaders = matrix.Appearance is not null && element.Element("ArtsReport.MatrixAppearance") is null
            && rows.FirstOrDefault()?.Name.LocalName == "Header" && columns.FirstOrDefault()?.Name.LocalName == "Header";
        matrix.UseNativeRowHeaders = GetBool(element, "ArtsReport.NativeRowHeaders", nativeRowHeaders);
        matrix.UseNativeColumnHeaders = GetBool(element, "ArtsReport.NativeColumnHeaders", nativeRowHeaders);
        matrix.UseNativeCorner = GetBool(element, "ArtsReport.NativeCorner", nativeRowHeaders);
        matrix.MergeRowHeaders = GetBool(element, "ArtsReport.MergeRowHeaders", nativeRowHeaders && !GetBool(element, "SplitRows", false));
        if (HasUnverifiedNativeMatrixAutoSize(element) || HasUnsupportedNativeMatrixZeroMaximum(element)
            || (grid.Element("TableRow") is not null && !HasSupportedMatrixAppearance(grid, matrix.Appearance)) || (element.Element("TableColumn") is not null && matrix.ColumnSizes is null))
            ReportUnsupported(element, options, "FRX_MATRIX_TEMPLATE_UNSUPPORTED", "Matrix原生模板仍含未支持的完整自动测量、跨度、格式、子对象或交互；已恢复可识别的维度、首个指标及尺寸策略/外观，请保留原模板。");
        matrix.CornerText = GetString(element, "CornerText") ?? "项目";
        matrix.NullDimensionText = GetString(element, "NullText") ?? "(空)";
        matrix.EmptyCellText = GetString(element, "EmptyText") ?? string.Empty;
        matrix.TotalText = GetString(element, "TotalText") ?? "合计";
        ApplyMatrixTemplateLabels(matrix, element);
        matrix.CellStyleRules = element.Elements("MatrixCellStyle").Select(MapMatrixCellStyle).ToList();
        ApplyCommonProperties(matrix, element, "MatrixObject", 302.4, 151.2);
        return matrix;
    }

    /// <summary>读取 FRX 中的 Matrix 聚合值条件样式扩展节点。</summary>
    private static MatrixCellStyleRule MapMatrixCellStyle(XElement element)
    {
        return new MatrixCellStyleRule
        {
            Name = GetString(element, "Name") ?? "条件样式",
            MinimumValue = GetNullableDouble(element, "Minimum"),
            MaximumValue = GetNullableDouble(element, "Maximum"),
            Target = Enum.TryParse(GetString(element, "Target"), true, out MatrixCellStyleTarget target) ? target : MatrixCellStyleTarget.Detail,
            Foreground = NormalizeColor(GetString(element, "TextFill"), null),
            Background = NormalizeColor(GetString(element, "Fill"), null),
            FontSize = GetNullableDouble(element, "FontSize"),
            Bold = GetNullableBool(element, "Bold"),
            Italic = GetNullableBool(element, "Italic"),
        };
    }
    /// <summary>读取 FastReport Matrix 行列维度的表达式、标题和排序。</summary>
    private static MatrixDimensionDefinition MapMatrixDimension(XElement element)
    {
        return new MatrixDimensionDefinition
        {
            Expression = NormalizeLocalExpression(element, GetString(element, "Expression")) ?? string.Empty,
            Title = GetString(element, "Title") ?? string.Empty,
            SortByTotal = GetBool(element, "ArtsReport.SortByTotal", false),
            DisplayLabels = element.Elements("ArtsReport.DisplayLabel").Select(label => label.Value).ToList(),
            SortDirection = Enum.TryParse(GetString(element, "Sort"), true, out ReportSortDirection direction) ? direction
                : element.Name.LocalName == "Header" ? ReportSortDirection.Ascending : ReportSortDirection.None,
        };
    }
    private static ShapeObject MapShape(XElement element)
    {
        ShapeObject shape = new() { Kind = ParseShapeKind(GetString(element, "Shape")), StrokeColor = GetString(element, "Border.Color") ?? "#000000", StrokeWidth = MapStrokePointWidth(element) };
        ApplyCommonProperties(shape, element, "ShapeObject", 75.6, 37.8);
        if (element.Name.LocalName is "PolyLineObject" or "PolylineObject") shape.Kind = ShapeKind.Polyline;
        if (element.Name.LocalName == "PolygonObject") shape.Kind = ShapeKind.Polygon;
        // 原生 Fill 和 Fill.Color 都描述轮廓内部。若留在通用背景，菱形四角会被外接矩形填满。
        shape.FillColor = shape.Kind == ShapeKind.Polyline ? null : shape.Background;
        if (shape.Kind != ShapeKind.Polyline) ReadShapeBrush(element, shape);
        shape.Background = null;
        if (shape.Kind is ShapeKind.Polyline or ShapeKind.Polygon)
        {
            ReadVertices(element, shape);
        }
        return shape;
    }

    /// <summary>兼容 FastReport 使用 RoundRectangle、内部历史枚举使用 RoundedRectangle 的命名差异。</summary>
    private static ShapeKind ParseShapeKind(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "roundrectangle" or "roundedrectangle" => ShapeKind.RoundedRectangle,
        "ellipse" => ShapeKind.Ellipse,
        "triangle" => ShapeKind.Triangle,
        "diamond" => ShapeKind.Diamond,
        "polyline" => ShapeKind.Polyline,
        "polygon" => ShapeKind.Polygon,
        _ => ShapeKind.Rectangle,
    };

    /// <summary>按 FRX 格式写出形状名称。</summary>
    private static string MapShapeName(ShapeKind kind) => kind == ShapeKind.RoundedRectangle ? "RoundRectangle" : kind.ToString();

    private static LineObject MapLine(XElement element)
    {
        string color = GetString(element, "Border.Color") ?? "#000000";
        LineObject line = new()
        {
            // 原生直线可使用命名色或分量值，统一投影为渲染器可读的 RGB。无法识别时保留原属性。
            Color = NormalizeColor(color, color) ?? color,
            StrokeWidth = MapStrokePointWidth(element),
            Diagonal = GetBool(element, "Diagonal", false),
            Reverse = GetBool(element, "Reverse", false),
            StartCap = MapLineCap(element, "StartCap"),
            EndCap = MapLineCap(element, "EndCap"),
            DashPattern = ParseDashPattern(GetString(element, "DashPattern")),
        };
        // 显式节奏优先。标准图案使用相对线宽，实际的像素或磅换算只由绘制端执行一次。
        if (line.DashPattern.Count == 0 && Enum.TryParse(GetString(element, "Border.Style"), true, out ReportBorderStyle style)
            && style is ReportBorderStyle.Dot or ReportBorderStyle.Dash or ReportBorderStyle.DashDot or ReportBorderStyle.DashDotDot)
            line.DashPattern = LineDashPattern.FromStyle(style);
        // 原生直线以有符号的端点位移表示，缺省轴为零。笔画粗细不能参与方向判断或撑高明细带。
        ApplyCommonProperties(line, element, nameof(LineObject), 0, 0);
        MapScriptEvents(element, line, "AfterData");
        return line;
    }

    /// <summary>FRX普通Border.Width为像素，但内部Shape/Line专用笔画为磅；非法宽度按默认1px处理。</summary>
    private static double MapStrokePointWidth(XElement element)
    {
        double pixels = GetDouble(element, "Border.Width", 1);
        return Math.Max(.1, ReportUnitConverter.PixelsToPoints(double.IsFinite(pixels) && pixels > 0 ? pixels : 1));
    }

    /// <summary>保存专用磅笔画为FRX像素，使用往返格式避免每次保存把小数线宽继续量化。</summary>
    private static string FormatStrokePixelWidth(double points) =>
        ReportUnitConverter.PointsToPixels(double.IsFinite(points) && points > 0 ? Math.Max(.1, points) : .75).ToString("R", CultureInfo.InvariantCulture);

    /// <summary>读取一组 FastReport 线帽复合属性并收敛非法尺寸。</summary>
    private static LineCapSettings MapLineCap(XElement element, string prefix) => new()
    {
        Style = Enum.TryParse(GetString(element, prefix + ".Style"), true, out LineCapStyle style) ? style : LineCapStyle.None,
        Width = Math.Clamp(GetDouble(element, prefix + ".Width", 8), .1, 100),
        Height = Math.Clamp(GetDouble(element, prefix + ".Height", 8), .1, 100),
    };

    /// <summary>解析逗号、分号或空格分隔的FRX节奏，有限非正项按官方规则原位替换1，不改变其他源模型的准备规则。</summary>
    private static List<double> ParseDashPattern(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        string[] parts = value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<double> values = parts
            .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : double.NaN);
        return NormalizeFrxDashPattern(parts.Length <= 64 ? values.ToArray() : values).ToList();
    }

    /// <summary>只在FRX读写适配中将有限非正项原位替换为1，再复用既有幅值、项数和奇偶规范；不修改用户集合。</summary>
    /// <param name="values">FRX解析值或调用方模型；null沿原写出规则视为空节奏，非有限值保持原过滤行为。</param>
    /// <returns>规范后的独立节奏；有界列表仍物化为列表形态，让62项长规范周期继续被幂等识别。</returns>
    private static IReadOnlyList<double> NormalizeFrxDashPattern(IEnumerable<double>? values)
    {
        IEnumerable<double>? replaced = values?.Select(value => double.IsFinite(value) && value <= 0 ? 1 : value);
        // 保留IReadOnlyList识别通道，不能因Select变成普通IEnumerable而把已经展开的长周期重新截成32项。
        return LineDashPattern.Normalize(values is IReadOnlyList<double> { Count: <= 64 } ? replaced?.ToArray() : replaced);
    }

    /// <summary>读取 FastReport 以 96 DPI 单位保存的左、上、右、下图片内边距。</summary>
    private static PicturePadding ParsePicturePadding(string? value)
    {
        double[] parts = (value ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? Math.Max(0, FromFastReportUnits(number)) : 0)
            .Concat([0d, 0d, 0d, 0d])
            .Take(4)
            .ToArray();
        return new PicturePadding { Left = parts[0], Top = parts[1], Right = parts[2], Bottom = parts[3] };
    }

    /// <summary>优先读取 ArtsReport 无损扩展，再兼容商业版 SizeMode 和旧版 Stretch 属性组合。</summary>
    private static PictureSizeMode MapPictureSizeMode(XElement element)
    {
        if (Enum.TryParse(GetString(element, "ArtsReport.SizeMode"), true, out PictureSizeMode extensionMode)) return extensionMode;
        string? sizeMode = GetString(element, "SizeMode");
        if (!string.IsNullOrWhiteSpace(sizeMode))
        {
            return sizeMode.Trim() switch
            {
                "StretchImage" or "Stretch" => PictureSizeMode.Stretch,
                "Zoom" => PictureSizeMode.Contain,
                "Cover" => PictureSizeMode.Cover,
                _ => PictureSizeMode.Normal,
            };
        }
        return GetBool(element, "Stretch", false)
            // 旧版模板省略 KeepAspectRatio 时按 StretchImage 处理；只有显式 true 才等比缩放。
            ? GetBool(element, "KeepAspectRatio", false) ? PictureSizeMode.Contain : PictureSizeMode.Stretch
            : PictureSizeMode.Normal;
    }

    private static CheckBoxObject MapCheckBox(XElement element)
    {
        CheckBoxObject checkBox = new()
        {
            IsChecked = GetBool(element, "Checked", true),
            DetailBandName = GetString(element, "ArtsReport.DetailBand"),
            DetailKeyField = GetString(element, "ArtsReport.DetailKey"),
            Expression = NormalizeExpression(GetString(element, "DataColumn") ?? GetString(element, "Expression"), element),
            Text = GetString(element, "Text") ?? string.Empty,
            CheckColor = GetString(element, "CheckColor") ?? "#000000",
            CheckedSymbol = Enum.TryParse(GetString(element, "CheckedSymbol"), true, out CheckBoxCheckedSymbol checkedSymbol) ? checkedSymbol : CheckBoxCheckedSymbol.Check,
            UncheckedSymbol = Enum.TryParse(GetString(element, "UncheckedSymbol"), true, out CheckBoxUncheckedSymbol uncheckedSymbol) ? uncheckedSymbol : CheckBoxUncheckedSymbol.None,
            CheckWidthRatio = Math.Clamp(GetDouble(element, "CheckWidthRatio", 1), .2, 2),
            HideIfUnchecked = GetBool(element, "HideIfUnchecked", false),
            Editable = GetBool(element, "Editable", false),
        };
        ApplyCommonProperties(checkBox, element, "CheckBoxObject", 75.6, 18.9);
        MapScriptEvents(element, checkBox, "AfterData");
        return checkBox;
    }

    private static RichTextObject MapRichText(XElement element)
    {
        string content = GetString(element, "Text") ?? element.Value;
        bool isRtf = content.TrimStart().StartsWith(@"{\rtf", StringComparison.OrdinalIgnoreCase);
        bool isHtml = !isRtf && content.Contains('<', StringComparison.Ordinal) && content.Contains('>', StringComparison.Ordinal);
        RichTextObject richText = new()
        {
            Content = content,
            Expression = NormalizeLocalExpression(element, GetString(element, "DataColumn")),
            IsHtml = isHtml,
            IsRtf = isRtf,
            OldBreakStyle = GetBool(element, "OldBreakStyle", false),
            ConvertRichText = GetBool(element, "ConvertRichText", true),
            KeepExpressionFormat = GetBool(element, "KeepExpressionFormat", true),
            Formats = ReadRichTextFormats(element),
            PicturesInParagraph = GetBool(element, "PicturesInParagraph", false),
        };
        ApplyCommonProperties(richText, element, "RichObject", 151.2, 75.6);
        return richText;
    }

    /// <summary>读取 FastReport 子报表的内部页面引用，并兼容 ArtsReport 外部模板扩展属性。</summary>
    private static SubreportObject MapSubreport(XElement element)
    {
        string? reportPageName = NormalizeReference(GetString(element, "ReportPage"));
        SubreportObject subreport = new()
        {
            ReportPageName = reportPageName,
            PrintOnParent = GetBool(element, "PrintOnParent", false),
            TemplateReference = GetString(element, "TemplateReference") ?? reportPageName ?? string.Empty,
            DataSourceName = NormalizeReference(GetString(element, "DataSource")),
        };
        ApplyCommonProperties(subreport, element, "SubreportObject", 151.2, 75.6);
        MapScriptEvents(element, subreport);
        return subreport;
    }
    private static void ApplyCommonProperties(ReportComponent component, XElement element, string defaultName, double defaultWidth, double defaultHeight)
    {
        component.Name = GetString(element, "Name") ?? defaultName;
        component.Left = FromFastReportUnits(GetDouble(element, "Left", 0));
        component.Top = FromFastReportUnits(GetDouble(element, "Top", 0));
        component.Width = FromFastReportUnits(GetDouble(element, "Width", defaultWidth));
        component.Height = FromFastReportUnits(GetDouble(element, "Height", defaultHeight));
        component.CanGrow = GetBool(element, "CanGrow", false);
        component.CanShrink = GetBool(element, "CanShrink", false);
        component.GrowToBottom = GetBool(element, "GrowToBottom", false);
        component.ShiftMode = Enum.TryParse(GetString(element, "ShiftMode"), true, out ReportComponentShiftMode shiftMode)
            ? shiftMode
            : ReportComponentShiftMode.Always;
        component.Anchor = Enum.TryParse(GetString(element, "Anchor"), true, out ReportAnchorStyles anchor)
            ? anchor
            : ReportAnchorStyles.Left | ReportAnchorStyles.Top;
        component.Dock = Enum.TryParse(GetString(element, "Dock"), true, out ReportDockStyle dock)
            ? dock
            : ReportDockStyle.None;
        component.CanBreak = GetBool(element, "CanBreak", false);
        component.IsVisible = GetBool(element, "Visible", true);
        component.RepeatedBandOnly = string.Equals(GetString(element, "PrintOn"), "RepeatedBand", StringComparison.OrdinalIgnoreCase);
        component.IsLocked = (GetString(element, "Restrictions") ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(item => item is "DontMove" or "DontResize" or "DontDelete");
        component.StyleName = NormalizeReference(GetString(element, "Style"));
        ApplyInlineAppearance(component, element);
        ReadComponentCommercialAttributes(component, element);
    }

    private static void ApplyInlineAppearance(ReportComponent component, XElement element)
    {
        // 条码优先使用原生组合字体，再沿旧Font回退；四字段解析和局部继承只维护同一套规则。
        string? font = component is BarcodeObject ? NormalizeBarcodeFont(GetString(element, "Barcode.Font")) : null;
        font ??= GetString(element, "Font");
        if (!string.IsNullOrWhiteSpace(font))
        {
            component.FontFamily = font.Split(',').FirstOrDefault()?.Trim();
            component.FontSize = ParseFontSize(font, 10);
            var flags = ReadFontFlags(font);
            component.Bold = flags.Bold;
            component.Italic = flags.Italic;
            if (component is TextObject text && element.Name.LocalName == nameof(TextObject))
                text.Underline = flags.Underline;
        }
        ReadComponentFontInheritance(element, component);
        component.Foreground = NormalizeColor(GetString(element, "TextFill") ?? GetString(element, "TextFill.Color"), null);
        component.Background = NormalizeColor(GetString(element, "Fill.Color") ?? GetString(element, "Fill"), null);
        component.TextureFill = ReadTexture(element, "Fill");
        component.TextTextureFill = ReadTexture(element, "TextFill");
        if (component.TextureFill is not null) component.Background = null;
        if (component.TextTextureFill is not null) component.Foreground = null;
        if (GetString(element, "Fill") == "Glass")
            component.GlassBlend = Math.Clamp(GetDouble(element, "Fill.Blend", .2), 0, 1);
        component.BorderLines = ParseBorderLines(GetString(element, "Border.Lines"));
        component.BorderColor = NormalizeColor(GetString(element, "Border.Color"), "#000000") ?? "#000000";
        component.BorderWidth = Math.Max(0, GetDouble(element, "Border.Width", 1));
    }
    private static void MapParameters(XElement root, ReportDocument report)
    {
        // 旧版 SQL 数据源也使用 Parameter 元素；它属于查询，不可同时污染报表参数命名空间。
        int count = 0;
        foreach (XElement parameter in root.Descendants("Parameter").Where(element =>
            !element.Ancestors().Any(parent => parent.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal) || parent.Name.LocalName == "Parameter")))
        {
            report.Parameters.Add(ReadReportParameter(parameter, 1, ref count));
        }
        _ = ReportParameterTree.Enumerate(report.Parameters);
    }

    /// <summary>递归读取参数父子而非把Descendants摊平；SQL查询参数仍由独立映射负责。</summary>
    private static ReportParameter ReadReportParameter(XElement element, int depth, ref int count)
    {
        if (depth > ReportParameterTree.MaximumDepth || ++count > ReportParameterTree.MaximumNodes) throw new ReportTemplateSerializationException("FRX参数树超过深度或节点预算。");
        string name = GetString(element, "Name") ?? "";
        ReportParameter parameter = new() { Name = name, DisplayName = GetString(element, "Description") ?? name,
            DataType = NormalizeDataType(GetString(element, "DataType")), DefaultValue = GetString(element, "Expression") ?? GetString(element, "Value") };
        foreach (XElement child in element.Elements("Parameter")) parameter.Parameters.Add(ReadReportParameter(child, depth + 1, ref count));
        return parameter;
    }

    /// <summary>保存完整父子定义和各自默认值，不把运行覆盖写入模板；调用前验证树以拒绝循环。</summary>
    private static XElement WriteReportParameter(ReportParameter parameter)
    {
        XElement element = new("Parameter", new XAttribute("Name", parameter.Name), new XAttribute("Description", parameter.DisplayName), new XAttribute("DataType", $"System.{parameter.DataType}"));
        AddAttribute(element, "Expression", parameter.DefaultValue);
        foreach (ReportParameter child in parameter.Parameters) element.Add(WriteReportParameter(child));
        return element;
    }

    /// <summary>把 FRX 的事件处理器名称映射到统一组件脚本事件集合。</summary>
    private static void MapScriptEvents(XElement element, ReportComponent component, params string[] additionalEventNames)
    {
        IEnumerable<string> eventNames = new[] { "BeforePrint", "AfterPrint", "Click", "MouseEnter", "MouseLeave" }
            .Concat(additionalEventNames)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string eventName in eventNames)
        {
            string? handler = GetString(element, eventName + "Event");
            if (!string.IsNullOrWhiteSpace(handler)) component.ScriptEvents.Add(new ReportScriptEventBinding { EventName = eventName, Code = handler });
        }
    }

    private static string NormalizeDataType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "String";
        int separator = value.LastIndexOf('.');
        return separator >= 0 ? value[(separator + 1)..] : value;
    }

    private static string? NormalizeInlineExpressions(string? value, string brackets = "[,]", XElement? owner = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        (string open, string close) = GetBracketPair(brackets);
        return ReplaceBracketExpressions(value, open, close, inner =>
        {
            string normalized = NormalizeExpression($"[{inner}]", owner) ?? $"[{inner}]";
            return $"{open}{normalized[1..^1]}{close}";
        });
    }
    private static void MapConnections(XElement root, ReportDocument report)
    {
        foreach (XElement element in root.Descendants().Where(item => item.Name.LocalName.EndsWith("DataConnection", StringComparison.Ordinal) || item.Name.LocalName == "DataConnectionBase"))
        {
            string? name = GetString(element, "Name");
            if (string.IsNullOrWhiteSpace(name) || report.DataConnections.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            report.DataConnections.Add(new ReportDataConnection
            {
                Name = name,
                Alias = GetString(element, "Alias"),
                Enabled = GetBool(element, "Enabled", true),
                ReferenceName = GetString(element, "ReferenceName"),
                Provider = GetString(element, "Provider") ?? element.Name.LocalName,
                ConnectionString = GetString(element, "ConnectionString") ?? string.Empty,
                ConnectionStringExpression = NormalizeLocalExpression(element, GetString(element, "ConnectionStringExpression")),
                LoginPrompt = GetNullableBool(element, "LoginPrompt"),
                CommandTimeout = GetNullableInt(element, "CommandTimeout"),
                CanContainProcedures = GetNullableBool(element, "CanContainProcedures"),
                ProviderOptions = GetConnectionProviderOptions(element),
            });
        }
    }

    /// <summary>提取当前核心尚未识别的连接属性，确保第三方 Provider 配置可无损往返。</summary>
    private static Dictionary<string, string> GetConnectionProviderOptions(XElement element)
    {
        return element.Attributes()
            .Where(attribute => !attribute.IsNamespaceDeclaration && !KnownConnectionAttributes.Contains(attribute.Name.LocalName))
            .ToDictionary(attribute => attribute.Name.LocalName, attribute => attribute.Value, StringComparer.OrdinalIgnoreCase);
    }
    private static bool IsValidXmlElementName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        try { System.Xml.XmlConvert.VerifyName(value); return true; }
        catch (System.Xml.XmlException) { return false; }
    }
    /// <summary>将 FRX 允许引用的唯一计算列别名归到模型内部字段名，保留显示别名。重名、嵌套路径和普通列优先按真实结构解析。</summary>
    /// <param name="source">正在导入的字典数据源，仅检查它直接拥有的列。</param>
    /// <param name="name">内部数据源名，用于限定解析范围。</param>
    private static void RegisterCalculatedAliases(XElement source, string name)
    {
        if (source.Document is not { } document) return;
        var columns = source.Elements().Where(item => item.Name.LocalName is "Column" or "CalculatedColumn").ToArray();
        var names = columns.Select(column => (string?)column.Attribute("Name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in columns.Where(column => column.Attribute("Alias") is not null)
            .GroupBy(column => column.Attribute("Alias")!.Value, StringComparer.OrdinalIgnoreCase))
        {
            string alias = group.Key;
            if (string.IsNullOrWhiteSpace(alias) || alias.Contains('.') || names.Contains(alias) || group.Count() != 1) continue;
            var column = group.Single();
            if (column.Name != "CalculatedColumn" && !GetBool(column, "Calculated", false) ||
                string.IsNullOrWhiteSpace((string?)column.Attribute("Expression")) ||
                (string?)column.Attribute("Name") is not { Length: > 0 } field) continue;
            var aliases = document.Annotation<Dictionary<string, string>>();
            if (aliases is null) document.AddAnnotation(aliases = new(StringComparer.OrdinalIgnoreCase));
            aliases.TryAdd($"{name}.{alias}", $"{name}.{field}");
        }
    }

    private static void MapDataSources(XElement root, ReportDocument report)
    {
        foreach (XElement source in root.Descendants().Where(element => element.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal) && element.Name.LocalName != "Dictionary"))
        {
            string? name = GetString(source, "Name") ?? GetString(source, "Alias");
            if (string.IsNullOrWhiteSpace(name) || report.DataSources.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string? query = GetString(source, "ProcedureName") ?? GetString(source, "SelectCommand") ?? GetString(source, "CommandText");
            string? explicitConnectionName = NormalizeReference(GetString(source, "Connection"));
            string? parentConnectionName = FindParentConnectionName(source);
            string? objectReference = GetBusinessObjectReferenceName(source);
            string? content = GetString(source, "ArtsReport.InlineJson");
            bool inlineJson = source.Name.LocalName == "BusinessObjectDataSource" && ReportDataSource.StartsWithJsonContainer(content)
                && explicitConnectionName is null && parentConnectionName is null;
            ReportDataSource dataSource = new()
            {
                Name = name,
                Alias = GetString(source, "Alias"),
                Enabled = GetBool(source, "Enabled", true),
                ReferenceName = objectReference,
                Kind = inlineJson ? ReportDataSourceKind.Json :
                    string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(explicitConnectionName) && string.IsNullOrWhiteSpace(parentConnectionName) ? ReportDataSourceKind.Object : ReportDataSourceKind.Sql,
                Source = inlineJson ? content! : objectReference ?? GetString(source, "TableName") ?? name,
                Query = query,
                // 新版和真实商业模板通常依赖 XML 父子关系，不额外写 Connection 属性；旧模板显式属性优先。
                ConnectionName = explicitConnectionName ?? parentConnectionName,
                TableName = GetString(source, "TableName"),
                IsStoredProcedure = string.Equals(GetString(source, "CommandType"), "StoredProcedure", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(GetString(source, "ProcedureName")),
            };
            RegisterCalculatedAliases(source, name);
            foreach ((XElement Column, string Path) columnInfo in EnumerateColumns(source, null))
            {
                string? columnName = GetString(columnInfo.Column, "Name");
                if (string.IsNullOrWhiteSpace(columnName)) continue;
                dataSource.Fields.Add(new ReportDataField
                {
                    Name = columnName,
                    DisplayName = GetString(columnInfo.Column, "Alias") ?? columnName,
                    Enabled = GetBool(columnInfo.Column, "Enabled", true),
                    DataType = NormalizeDataType(GetString(columnInfo.Column, "DataType")),
                    Path = columnInfo.Path,
                    Expression = NormalizeLocalExpression(source, GetString(columnInfo.Column, "Expression")),
                });
            }
            foreach (XElement parameter in source.Elements().Where(element => element.Name.LocalName is "CommandParameter" or "ProcedureParameter" or "Parameter"))
            {
                string? parameterName = GetString(parameter, "Name");
                if (string.IsNullOrWhiteSpace(parameterName)) continue;
                dataSource.Parameters.Add(new ReportDataParameter
                {
                    Name = parameterName,
                    DataType = NormalizeDataType(GetString(parameter, "DataType")),
                    Expression = NormalizeLocalExpression(parameter, GetString(parameter, "Expression")),
                    DefaultValue = GetString(parameter, "DefaultValue") ?? GetString(parameter, "Value"),
                    Size = ParseParameterSize(parameter),
                    Direction = ParseParameterDirection(parameter),
                    Precision = ParseParameterByte(parameter, "ArtsReport.Precision"),
                    Scale = ParseParameterByte(parameter, "ArtsReport.Scale"),
                });
            }
            report.DataSources.Add(dataSource);
        }
    }

    /// <summary>仅缺省长度采用驱动默认，损坏值和低于 MAX 约定的长度必须拒绝。</summary>
    private static int ParseParameterSize(XElement element)
    {
        string? value = GetString(element, "Size");
        if (value is null) return 0;
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int size) && size >= -1) return size;
        throw new ReportTemplateSerializationException($"查询参数 {GetString(element, "Name")} 的 Size 必须为 -1 到 2147483647 的整数。");
    }

    /// <summary>扩展数值元数据必须显式校验，不能把损坏属性静默当成驱动默认值。</summary>
    private static byte? ParseParameterByte(XElement element, string attribute)
    {
        string? value = GetString(element, attribute);
        if (value is null) return null;
        if (byte.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out byte result)) return result;
        throw new ReportTemplateSerializationException($"查询参数 {GetString(element, "Name")} 的 {attribute} 必须为 0 到 255 的整数。");
    }

    /// <summary>参数方向非法时拒绝导入，避免把输出参数静默改为输入。</summary>
    private static System.Data.ParameterDirection ParseParameterDirection(XElement element)
    {
        string? value = GetString(element, "Direction");
        if (value is null) return System.Data.ParameterDirection.Input;
        if (Enum.TryParse(value, true, out System.Data.ParameterDirection direction) && Enum.IsDefined(direction)) return direction;
        throw new ReportTemplateSerializationException($"查询参数 {GetString(element, "Name")} 的 Direction 无效。");
    }

    /// <summary>从 TableDataSource 的父级 Provider 节点推断连接名称；顶层数据源返回空。</summary>
    private static string? FindParentConnectionName(XElement source)
    {
        XElement? parent = source.Parent;
        if (parent is null || !IsConnectionElement(parent)) return null;
        return NormalizeReference(GetString(parent, "Name"));
    }

    /// <summary>判断元素是否为 FastReport 的具体或抽象数据连接节点。</summary>
    private static bool IsConnectionElement(XElement element)
    {
        return element.Name.LocalName.EndsWith("DataConnection", StringComparison.Ordinal) ||
            element.Name.LocalName == "DataConnectionBase";
    }

    /// <summary>每层PropName属于当前业务对象，按祖先链组合；顶层平面字段的完整PropName仍原样保留。</summary>
    private static IEnumerable<(XElement Column, string Path)> EnumerateColumns(XElement parent, string? parentPath)
    {
        foreach (XElement column in parent.Elements().Where(element => element.Name.LocalName is "Column" or "CalculatedColumn"))
        {
            string name = GetString(column, "PropName") ?? GetString(column, "Name") ?? string.Empty;
            string path = string.IsNullOrWhiteSpace(parentPath) ? name : $"{parentPath}.{name}";
            yield return (column, path);
            foreach ((XElement nestedColumn, string nestedPath) in EnumerateColumns(column, path)) yield return (nestedColumn, nestedPath);
        }
    }

    private static void MapDataRelations(XElement root, ReportDocument report)
    {
        foreach (XElement element in root.Descendants("Relation"))
        {
            string? name = GetString(element, "Name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            report.DataRelations.Add(new ReportDataRelation { Name = name, ReferenceName = GetString(element, "ReferenceName") ?? string.Empty,
                ParentDataSourceName = NormalizeReference(GetString(element, "ParentDataSource")) ?? string.Empty, ChildDataSourceName = NormalizeReference(GetString(element, "ChildDataSource")) ?? string.Empty,
                ParentColumns = GetString(element, "ParentColumns") ?? string.Empty, ChildColumns = GetString(element, "ChildColumns") ?? string.Empty, Enabled = GetBool(element, "Enabled", true) });
        }
    }
    private static void MapStyles(XElement root, ReportDocument report)
    {
        foreach (XElement style in root.Descendants("Style"))
        {
            string? name = GetString(style, "Name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            string font = GetString(style, "Font") ?? string.Empty;
            var flags = ReadFontFlags(font);
            report.Styles.Add(new ReportStyle
            {
                Name = name,
                FontFamily = font.Split(',').FirstOrDefault()?.Trim() is { Length: > 0 } family ? family : "Arial",
                FontSize = ParseFontSize(font, 10),
                Foreground = NormalizeColor(GetString(style, "TextFill"), "#000000") ?? "#000000",
                Background = NormalizeColor(GetString(style, "Fill") ?? GetString(style, "Fill.Color"), null),
                Bold = flags.Bold,
                Italic = flags.Italic,
                Underline = flags.Underline,
                BorderLines = ParseBorderLines(GetString(style, "Border.Lines")),
                BorderColor = NormalizeColor(GetString(style, "Border.Color"), "#000000") ?? "#000000",
                BorderWidth = GetDouble(style, "Border.Width", 1),
                ApplyFont = GetBool(style, "ApplyFont", true),
                ApplyTextFill = GetBool(style, "ApplyTextFill", true),
                ApplyFill = GetBool(style, "ApplyFill", true),
                ApplyBorder = GetBool(style, "ApplyBorder", true),
            });
        }
    }

    private static double ParseFontSize(string font, double defaultValue)
    {
        foreach (string part in font.Split(','))
        {
            string normalized = part.Replace("pt", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
            {
                return size;
            }
        }

        return defaultValue;
    }

    private static ReportBorderLines ParseBorderLines(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return ReportBorderLines.None;
        string normalized = value.Replace(";", ",", StringComparison.Ordinal).Replace("|", ",", StringComparison.Ordinal);
        return Enum.TryParse(normalized, true, out ReportBorderLines lines) ? lines : ReportBorderLines.None;
    }
    /// <summary>读取FRX十六进制、RGB/ARGB字节及固定命名颜色；系统主题色和未知名字不臆造颜色。</summary>
    private static string? NormalizeColor(string? value, string? defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultValue;
        int start = value.IndexOf('[');
        int end = value.IndexOf(']');
        string color = start >= 0 && end > start ? value[(start + 1)..end] : value;
        int hexIndex = color.IndexOf('#');
        if (hexIndex >= 0 && color.Length >= hexIndex + 7) return color.Substring(hexIndex, Math.Min(color.Length - hexIndex, 9));
        color = color.Trim();
        if (string.Equals(color, "transparent", StringComparison.OrdinalIgnoreCase)) return null;
        string[] parts = color.Split(',');
        if (parts.Length is 3 or 4)
        {
            List<byte> channels = [];
            foreach (string part in parts)
            {
                if (!byte.TryParse(part.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out byte channel)) return defaultValue;
                channels.Add(channel);
            }
            return "#" + string.Concat(channels.Select(channel => channel.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        }
        // Color属于跨平台System.Drawing.Primitives，未引入GDI+或System.Drawing.Common。
        System.Drawing.Color named = System.Drawing.Color.FromName(color);
        if (!named.IsKnownColor || named.IsSystemColor) return defaultValue;
        return $"#{named.R:x2}{named.G:x2}{named.B:x2}";
    }

    private static string? NormalizeReference(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim().Trim('[', ']');
    }

    /// <summary>独立行源、带规则等沿用原先无所属组件的解析语义，仅设计器需要保留原表达式的表名。</summary>
    /// <param name="owner">用来获取本次导入策略的节点，其外层带不改变独立行源。</param>
    /// <param name="value">模板中的表达式内容。</param>
    /// <returns>空白返回空，常规宿主仍以 Fields 表示这些局部字段。</returns>
    private static string? NormalizeLocalExpression(XElement owner, string? value) =>
        NormalizeExpression(value, owner, local: true);

    /// <summary>设计器保留显式来源，常规读取器按原策略把当前行引用转换为 Fields。</summary>
    /// <param name="value">模板中待处理的表达式。</param>
    /// <param name="owner">所属节点，用于判定导入策略和最近的数据带。</param>
    /// <param name="local">常规读取时只用本地行约定，不继承外层带的表名。</param>
    /// <returns>规范化的表达式，空白时返回空。</returns>
    private static string? NormalizeExpression(string? value, XElement? owner = null, bool local = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string expression = value.Trim();
        if (owner?.Document?.Annotation<Dictionary<string, string>>() is { Count: > 0 } aliases)
        {
            expression = ReportTextExpressionParser.RewriteCode(expression, code =>
                System.Text.RegularExpressions.Regex.Replace(code, @"\[([^\[\]]+)\]", match =>
                    aliases.TryGetValue(match.Groups[1].Value, out var path) ? $"[{path}]" : match.Value,
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        }
        if (owner?.Document?.Annotation<FrxReportTemplateSerializer>() is { UseQualifiedFieldNames: true }) return expression;
        var sources = owner?.Document?.Annotation<HashSet<string>>();
        var dialogMembers = owner?.Document?.Root?.Elements("DialogPage").SelectMany(page => page.Elements());
        if (local) owner = null;
        // 仅当前带字段省略表名，避免跨表字段另存时被错误改绑。
        string? current = (string?)owner?.Ancestors("DataBand").FirstOrDefault()?.Attribute("DataSource");
        // 分组头尾沿用分组数据行，不能降为独立表首行。未绑定的普通尾带仍允许显式跨表引用。
        if (current is null && owner?.Ancestors().Any(b => b.Name.LocalName is "GroupHeaderBand" or "GroupFooterBand") == true)
            current = sources?.Count == 1 ? sources.Single() : (string?)owner.Ancestors("GroupHeaderBand").FirstOrDefault()?.Descendants("DataBand").FirstOrDefault()?.Attribute("DataSource");
        // 函数参数里的小数点不是表名分隔符，例如 [FormatNumber(-1234.56, 1)]。
        return ReportTextExpressionParser.RewriteCode(expression, code => System.Text.RegularExpressions.Regex.Replace(code, @"\[([^\[\].]+)\.([^\[\]]+)\]", match =>
        {
            string root = match.Groups[1].Value;
            if (dialogMembers?.Any(control => (string?)control.Attribute("Name") == root) == true) return match.Value;
            if (!ReportFieldReference.CanQualifySource(root) || root.Contains('(') && match.Groups[2].Value.Contains(')')) return match.Value;
            string field = match.Value[1..^1];
            string? source = sources is null ? null : ReportFieldReference.FindSource(field, sources, static name => name);
            if (!local && source is not null && !string.Equals(current, source, StringComparison.OrdinalIgnoreCase)) return match.Value;
            return $"[Fields.{field[((source ?? root).Length + 1)..]}]";
        }, System.Text.RegularExpressions.RegexOptions.CultureInvariant));
    }

    private static bool IsPureExpression(string? value, string brackets = "[,]")
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        (string open, string close) = GetBracketPair(brackets);
        string trimmed = value.Trim();
        var expressions = ReportTextExpressionParser.Find(trimmed, open, close);
        return expressions.Count == 1 && expressions[0].Index == 0 && expressions[0].Length == trimmed.Length;
    }

    /// <summary>把自定义括号包裹的表达式规范化为统一模型使用的方括号表达式。</summary>
    private static string? NormalizeBracketExpression(string? value, string brackets, XElement? owner = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        (string open, string close) = GetBracketPair(brackets);
        string trimmed = value.Trim();
        if (!trimmed.StartsWith(open, StringComparison.Ordinal) || !trimmed.EndsWith(close, StringComparison.Ordinal)) return NormalizeExpression(trimmed, owner);
        return NormalizeExpression($"[{trimmed[open.Length..^close.Length]}]", owner);
    }

    /// <summary>规范化 FastReport Brackets 属性；无效配置回退到默认方括号。</summary>
    private static string NormalizeBrackets(string? brackets)
    {
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        return $"{open},{close}";
    }

    /// <summary>解析已经规范化的表达式起止分隔符。</summary>
    private static (string Open, string Close) GetBracketPair(string? brackets) => ReportTextExpressionParser.ResolveDelimiters(brackets);

    /// <summary>使用布局共用的配对规则替换最外层表达式，不截断嵌套字段或引号内分隔符。</summary>
    private static string ReplaceBracketExpressions(string text, string open, string close, Func<string, string> replace)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return ReportTextExpressionParser.Replace(text, open, close, match => replace(match.InnerText));
    }

    private static TextHorizontalAlignment MapHorizontalAlignment(string? value) => value?.ToLowerInvariant() switch
    {
        "center" => TextHorizontalAlignment.Center, "right" => TextHorizontalAlignment.Right,
        "justify" => TextHorizontalAlignment.Justify, _ => TextHorizontalAlignment.Left,
    };

    private static TextVerticalAlignment MapVerticalAlignment(string? value) => value?.ToLowerInvariant() switch
    {
        "center" => TextVerticalAlignment.Center, "bottom" => TextVerticalAlignment.Bottom, _ => TextVerticalAlignment.Top,
    };

    private static BarcodeKind MapBarcodeKind(string? value)
    {
        string normalized = value ?? string.Empty;
        // 必须先识别完整名称，避免通用 UPC 和 ITF 分支把不同码制静默降级。
        switch (normalized.Replace("-", "").Replace(" ", "").ToUpperInvariant())
        {
            case "2/5INDUSTRIAL": return BarcodeKind.Industrial2Of5;
            case "2/5MATRIX": return BarcodeKind.Matrix2Of5;
            case "DEUTSCHEIDENTCODE": return BarcodeKind.DeutscheIdentcode;
            case "DEUTSCHELEITCODE": return BarcodeKind.DeutscheLeitcode;
            case "MSI": return BarcodeKind.Msi;
            case "PLESSEY": return BarcodeKind.Plessey;
            case "POSTNET": return BarcodeKind.PostNet;
            case "INTELLIGENTMAIL(USPS)": return BarcodeKind.UspsIntelligentMail;
            case "JAPANPOST4STATECODE": return BarcodeKind.JapanPost;
            case "MAXICODE": return BarcodeKind.MaxiCode;
            case "AZTEC": return BarcodeKind.Aztec;
            case "CODE39EXTENDED": return BarcodeKind.Code39Extended;
            case "CODE93EXTENDED": return BarcodeKind.Code93Extended;
            case "UPCE0": return BarcodeKind.UpcE0;
            case "UPCE1": return BarcodeKind.UpcE1;
            case "SUPPLEMENT2" or "2DIGITSUPPLEMENT": return BarcodeKind.Supplement2;
            case "SUPPLEMENT5" or "5DIGITSUPPLEMENT": return BarcodeKind.Supplement5;
            case "ITF14": return BarcodeKind.Itf14;
            case "PHARMACODE": return BarcodeKind.Pharmacode;
            case "DATAMATRIX": return BarcodeKind.DataMatrix;
            case "GS1DATAMATRIX": return BarcodeKind.Gs1DataMatrix;
            case "GS1DATABAROMNIDIRECTIONAL" or "GS1DATABAR" or "RSS14": return BarcodeKind.Gs1DataBar;
            case "GS1DATABAREXPANDED" or "RSSEXPANDED": return BarcodeKind.Gs1DataBarExpanded;
            case "GS1DATABAREXPANDEDSTACKED" or "RSSEXPANDEDSTACKED": return BarcodeKind.Gs1DataBarExpandedStacked;
            case "GS1DATABARSTACKED" or "RSSSTACKED": return BarcodeKind.Gs1DataBarStacked;
            case "GS1DATABARSTACKEDOMNIDIRECTIONAL" or "RSSSTACKEDOMNIDIRECTIONAL": return BarcodeKind.Gs1DataBarStackedOmnidirectional;
            case "GS1DATABARLIMITED" or "RSSLIMITED": return BarcodeKind.Gs1DataBarLimited;
            case "GS1DATABARTRUNCATED" or "RSS14TRUNCATED" or "RSSTRUNCATED": return BarcodeKind.Gs1DataBarTruncated;
            case "PDF417": return BarcodeKind.Pdf417;
            case string unsupported when unsupported.StartsWith("GS1DATABAR", StringComparison.Ordinal):
                throw new ReportTemplateSerializationException($"未支持该 GS1 DataBar 变体，无法映射 {value}。");
            case "GS1128" or "GS1128(UCC/EAN128)" or "EAN128" or "UCC128" or "UCC/EAN128": return BarcodeKind.Gs1Code128;
        }
        if (normalized.Contains("QR", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.QrCode;
        if (normalized.Contains("93", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Code93;
        if (normalized.Contains("39", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Code39;
        if (normalized.Contains("EAN8", StringComparison.OrdinalIgnoreCase) || normalized.Contains("EAN-8", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Ean8;
        if (normalized.Contains("EAN13", StringComparison.OrdinalIgnoreCase) || normalized.Contains("EAN-13", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Ean13;
        if (normalized.Contains("UPC", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.UpcA;
        if (normalized.Contains("Interleaved", StringComparison.OrdinalIgnoreCase) || normalized.Contains("ITF", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Interleaved2Of5;
        if (normalized.Contains("Codabar", StringComparison.OrdinalIgnoreCase)) return BarcodeKind.Codabar;
        return BarcodeKind.Code128;
    }

    private static ChartLegendPosition MapLegendPosition(string? value)
    {
        if (Enum.TryParse(value, true, out ChartLegendPosition parsed)) return parsed;
        return value?.ToLowerInvariant() switch
        {
            "l" or "left" => ChartLegendPosition.Left,
            "t" or "top" => ChartLegendPosition.Top,
            "b" or "bottom" => ChartLegendPosition.Bottom,
            "tr" or "topright" => ChartLegendPosition.TopRight,
            _ => ChartLegendPosition.Right,
        };
    }

    private static ChartKind MapChartKind(string? value)
    {
        if (value?.Contains("Doughnut", StringComparison.OrdinalIgnoreCase) == true || value?.Contains("Donut", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.Doughnut;
        if (value?.Contains("Pie", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.Pie;
        if (value?.Contains("Radar", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.Radar;
        if (value?.Contains("Area", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.Area;
        if (value?.Contains("Stacked", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.StackedBar;
        if (value?.Contains("HorizontalBar", StringComparison.OrdinalIgnoreCase) == true) return ChartKind.HorizontalBar;
        if (value?.Contains("Line", StringComparison.OrdinalIgnoreCase) == true || string.Equals(value, "Spline", StringComparison.OrdinalIgnoreCase)) return ChartKind.Line;
        return ChartKind.Bar;
    }

    /// <summary>读取系列级图表类型；没有声明时返回空值，让系列继承图表根类型。</summary>
    private static ChartKind? MapOptionalChartKind(string? value) => string.IsNullOrWhiteSpace(value) ? null : MapChartKind(value);

    private static MatrixAggregateKind MapAggregateKind(string? value) => value?.ToLowerInvariant() switch
    {
        "count" => MatrixAggregateKind.Count, "avg" or "average" => MatrixAggregateKind.Average,
        "min" or "minimum" => MatrixAggregateKind.Minimum, "max" or "maximum" => MatrixAggregateKind.Maximum,
        _ => MatrixAggregateKind.Sum,
    };
    private static bool IsBandElement(XElement element)
    {
        return element.Name.LocalName.EndsWith("Band", StringComparison.Ordinal);
    }

    private static ReportBandKind MapBandKind(string name)
    {
        return name switch
        {
            "ReportTitleBand" => ReportBandKind.ReportTitle,
            "PageHeaderBand" => ReportBandKind.PageHeader,
            "OverlayBand" => ReportBandKind.Overlay,
            "DataBand" => ReportBandKind.Data,
            "ChildBand" => ReportBandKind.Child,
            "GroupHeaderBand" => ReportBandKind.GroupHeader,
            "GroupFooterBand" => ReportBandKind.GroupFooter,
            "PageFooterBand" => ReportBandKind.PageFooter,
            "ReportSummaryBand" => ReportBandKind.ReportSummary,
            "DataHeaderBand" => ReportBandKind.DataHeader,
            "DataFooterBand" => ReportBandKind.DataFooter,
            "ColumnHeaderBand" => ReportBandKind.ColumnHeader,
            "ColumnFooterBand" => ReportBandKind.ColumnFooter,
            _ => ReportBandKind.Data,
        };
    }

    private static string? GetString(XElement element, string name)
    {
        return element.Attribute(name)?.Value;
    }

    private static bool GetBool(XElement element, string name, bool defaultValue)
    {
        string? value = GetString(element, name);
        return bool.TryParse(value, out bool result) ? result : defaultValue;
    }
    private static double? GetNullableDouble(XElement element, string name)
    {
        string? value = GetString(element, name);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) ? result : null;
    }

    private static int? GetNullableInt(XElement element, string name)
    {
        string? value = GetString(element, name);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : null;
    }
    private static bool? GetNullableBool(XElement element, string name)
    {
        string? value = GetString(element, name);
        return bool.TryParse(value, out bool result) ? result : null;
    }
    private static double GetDouble(XElement element, string name, double defaultValue)
    {
        string? value = GetString(element, name);

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result))
        {
            return result;
        }

        return defaultValue;
    }

    private static double FromFastReportUnits(double value)
    {
        return value / 3.78;
    }
}

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>ODS日期格式转换的词法项；字面量和字段严格区分，避免引号中的m或d参与字段判断。</summary>
/// <param name="Kind">小写普通字段、大写累计字段、l字面量、点或0小数占位。</param>
/// <param name="Text">实际字面量或原始重复字段。</param>
internal readonly record struct OdsDateTimeToken(char Kind, string Text);

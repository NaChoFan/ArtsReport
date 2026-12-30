#ifndef ARTSREPORT_NATIVE_H
#define ARTSREPORT_NATIVE_H

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
#define FA_NATIVE_EXPORT __declspec(dllimport)
#else
#define FA_NATIVE_EXPORT
#endif

#define FA_SUCCESS 0
#define FA_INVALID_ARGUMENT 1
#define FA_OPERATION_FAILED 2
#define FA_BUFFER_TOO_SMALL 3

FA_NATIVE_EXPORT int fa_get_printers(char* buffer, int buffer_size);
/* 按模板布局直接打印。options_json 可同时包含 templateFileName、dataSourceName、parameters、printerName、copies 等。
   printer_name 非空时优先，随后依次取选项、报表及系统默认打印机。 */
FA_NATIVE_EXPORT int fa_print_report(const char* template_content, const char* data_json, const char* printer_name, const char* options_json);
FA_NATIVE_EXPORT int fa_print_pdf(const char* pdf_path, const char* printer_name, const char* options_json);
FA_NATIVE_EXPORT int fa_render_preview_html(const char* template_content, const char* data_json, const char* output_html_path, const char* options_json);
FA_NATIVE_EXPORT int fa_export_pdf(const char* template_content, const char* data_json, const char* output_pdf_path, const char* options_json);
FA_NATIVE_EXPORT int fa_last_error(char* buffer, int buffer_size);

#ifdef __cplusplus
}
#endif

#endif

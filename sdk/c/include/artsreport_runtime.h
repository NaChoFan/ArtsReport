#ifndef ARTSREPORT_RUNTIME_H
#define ARTSREPORT_RUNTIME_H
#include <stdint.h>
#ifndef AR_EXPORT
#define AR_EXPORT
#endif
#ifdef __cplusplus
extern "C" {
#endif
#if defined(_WIN32) && !defined(_WIN64)
#define AR_CALL __stdcall
#else
#define AR_CALL
#endif
/* v1. UTF-8, Windows x86 stdcall, other platforms default C calling convention, calling thread owns all buffers. Choose one runtime per process.
 * Never unload Native AOT modules. 0 success, 1 invalid argument, 2 failure,
 * 3 output too small (do not replay a script), 4 feature not installed. */
enum ar_feature { AR_AOT=1, AR_JIT=2, AR_SCRIPTS=4, AR_DESKTOP=8 };
enum ar_dialog_mode { AR_PREVIEW=1, AR_DESIGN=2 };
enum ar_flags { AR_DESIGN_SAMPLE=1, AR_TRUSTED_SCRIPT=2, AR_REUSE_TRUSTED_HOST=4 };
AR_EXPORT int AR_CALL ar_capabilities(void);
AR_EXPORT int AR_CALL ar_last_error(char* buffer, int capacity);
/* Explicit execution of trusted C# only. Result is invariant text. */
AR_EXPORT int AR_CALL ar_execute_script(const char* script_utf8, char* output, int capacity);
AR_EXPORT int AR_CALL ar_dialog(void* owner, int mode, const char* template_path_utf8, const char* items_json_utf8, int flags);
/* A report handle belongs to one runtime. Calls on one handle are exclusive. */
AR_EXPORT int AR_CALL ar_create(intptr_t* report);
AR_EXPORT int AR_CALL ar_load(intptr_t report, const char* template_path_utf8);
AR_EXPORT int AR_CALL ar_register_data(intptr_t report, const char* name, const char* rows_json);
AR_EXPORT int AR_CALL ar_set_parameter(intptr_t report, const char* name, const char* value);
AR_EXPORT int AR_CALL ar_set_host_key(intptr_t report, const char* trusted_scope_utf8);
AR_EXPORT int AR_CALL ar_prepare(intptr_t report, int flags);
AR_EXPORT int AR_CALL ar_show_dialog(intptr_t report, void* owner, int mode, int flags);
AR_EXPORT int AR_CALL ar_export_prepared(intptr_t report, const char* path, int format); /* 1 PDF, 2 HTML */
AR_EXPORT int AR_CALL ar_print(intptr_t report, const char* printer_utf8, int copies);
AR_EXPORT int AR_CALL ar_destroy(intptr_t report);
#ifdef __cplusplus
}
#endif
#endif

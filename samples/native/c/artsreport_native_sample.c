#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#include <windows.h>
#define LIB_HANDLE HMODULE
#define LOAD_LIBRARY(path) LoadLibraryA(path)
#define LOAD_SYMBOL(handle, name) GetProcAddress(handle, name)
#define CLOSE_LIBRARY(handle) FreeLibrary(handle)
#else
#include <dlfcn.h>
#define LIB_HANDLE void*
#define LOAD_LIBRARY(path) dlopen(path, RTLD_NOW)
#define LOAD_SYMBOL(handle, name) dlsym(handle, name)
#define CLOSE_LIBRARY(handle) dlclose(handle)
#endif

#define FA_SUCCESS 0

typedef int (*fa_get_printers_fn)(char* buffer, int buffer_size);
typedef int (*fa_render_preview_html_fn)(const char* template_content, const char* data_json, const char* output_path, const char* options_json);
typedef int (*fa_export_pdf_fn)(const char* template_content, const char* data_json, const char* output_path, const char* options_json);
typedef int (*fa_last_error_fn)(char* buffer, int buffer_size);

static char* read_all_text(const char* path);
static void print_last_error(fa_last_error_fn fa_last_error);
static int check_result(int result, fa_last_error_fn fa_last_error);

int main(int argc, char** argv)
{
    const char* library_path = argc > 1 ? argv[1] : "ArtsReportPrint.dll";
    const char* template_path = argc > 2 ? argv[2] : "samples/templates/invoice.artsreport.json";
    const char* data_path = argc > 3 ? argv[3] : "samples/data/invoice-items.json";
    const char* html_path = argc > 4 ? argv[4] : "artifacts/native-sample/preview.html";
    const char* pdf_path = argc > 5 ? argv[5] : "artifacts/native-sample/preview.pdf";
    const char* options_json = "{\"templateFileName\":\"invoice.artsreport.json\",\"dataSourceName\":\"Items\"}";

    LIB_HANDLE library = LOAD_LIBRARY(library_path);
    if (library == NULL)
    {
        fprintf(stderr, "Cannot load native library: %s\n", library_path);
        return 1;
    }

    fa_get_printers_fn fa_get_printers = (fa_get_printers_fn)LOAD_SYMBOL(library, "fa_get_printers");
    fa_render_preview_html_fn fa_render_preview_html = (fa_render_preview_html_fn)LOAD_SYMBOL(library, "fa_render_preview_html");
    fa_export_pdf_fn fa_export_pdf = (fa_export_pdf_fn)LOAD_SYMBOL(library, "fa_export_pdf");
    fa_last_error_fn fa_last_error = (fa_last_error_fn)LOAD_SYMBOL(library, "fa_last_error");

    if (fa_get_printers == NULL || fa_render_preview_html == NULL || fa_export_pdf == NULL || fa_last_error == NULL)
    {
        fprintf(stderr, "Native library does not expose all required symbols.\n");
        CLOSE_LIBRARY(library);
        return 1;
    }

    char printers[4096] = { 0 };
    if (!check_result(fa_get_printers(printers, sizeof(printers)), fa_last_error))
    {
        CLOSE_LIBRARY(library);
        return 1;
    }

    printf("Printers:\n%s\n", printers);

    char* template_content = read_all_text(template_path);
    char* data_json = read_all_text(data_path);
    if (template_content == NULL || data_json == NULL)
    {
        fprintf(stderr, "Cannot read sample template or data.\n");
        free(template_content);
        free(data_json);
        CLOSE_LIBRARY(library);
        return 1;
    }

    if (!check_result(fa_render_preview_html(template_content, data_json, html_path, options_json), fa_last_error))
    {
        free(template_content);
        free(data_json);
        CLOSE_LIBRARY(library);
        return 1;
    }

    if (!check_result(fa_export_pdf(template_content, data_json, pdf_path, options_json), fa_last_error))
    {
        free(template_content);
        free(data_json);
        CLOSE_LIBRARY(library);
        return 1;
    }

    printf("HTML: %s\n", html_path);
    printf("PDF:  %s\n", pdf_path);

    free(template_content);
    free(data_json);
    CLOSE_LIBRARY(library);
    return 0;
}

static char* read_all_text(const char* path)
{
    FILE* file = fopen(path, "rb");
    if (file == NULL)
    {
        return NULL;
    }

    if (fseek(file, 0, SEEK_END) != 0)
    {
        fclose(file);
        return NULL;
    }

    long length = ftell(file);
    if (length < 0)
    {
        fclose(file);
        return NULL;
    }

    rewind(file);

    char* buffer = (char*)calloc((size_t)length + 1, sizeof(char));
    if (buffer == NULL)
    {
        fclose(file);
        return NULL;
    }

    size_t read = fread(buffer, sizeof(char), (size_t)length, file);
    fclose(file);

    if (read != (size_t)length)
    {
        free(buffer);
        return NULL;
    }

    return buffer;
}

static void print_last_error(fa_last_error_fn fa_last_error)
{
    char buffer[1024] = { 0 };
    int result = fa_last_error(buffer, sizeof(buffer));
    if (result == FA_SUCCESS)
    {
        fprintf(stderr, "%s\n", buffer);
    }
    else
    {
        fprintf(stderr, "Native call failed and last error cannot be read. Code: %d\n", result);
    }
}

static int check_result(int result, fa_last_error_fn fa_last_error)
{
    if (result == FA_SUCCESS)
    {
        return 1;
    }

    print_last_error(fa_last_error);
    return 0;
}

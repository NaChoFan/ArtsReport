#include "artsreport_native.h"

#include <stdio.h>
#include <stdlib.h>

static char* read_all_text(const char* path);
static int check_result(int result);

int main(int argc, char** argv)
{
    const char* template_path = argc > 1 ? argv[1] : "samples/templates/invoice.artsreport.json";
    const char* data_path = argc > 2 ? argv[2] : "samples/data/invoice-items.json";
    const char* html_path = argc > 3 ? argv[3] : "artifacts/sdk-c/preview.html";
    const char* pdf_path = argc > 4 ? argv[4] : "artifacts/sdk-c/preview.pdf";
    const char* options_json = "{\"templateFileName\":\"invoice.artsreport.json\",\"dataSourceName\":\"Items\"}";

    char printers[4096] = { 0 };
    if (!check_result(fa_get_printers(printers, sizeof(printers))))
    {
        return 1;
    }

    printf("Printers:\n%s\n", printers);

    char* template_content = read_all_text(template_path);
    char* data_json = read_all_text(data_path);
    if (template_content == NULL || data_json == NULL)
    {
        fprintf(stderr, "Cannot read template or data file.\n");
        free(template_content);
        free(data_json);
        return 1;
    }

    if (!check_result(fa_render_preview_html(template_content, data_json, html_path, options_json)))
    {
        free(template_content);
        free(data_json);
        return 1;
    }

    if (!check_result(fa_export_pdf(template_content, data_json, pdf_path, options_json)))
    {
        free(template_content);
        free(data_json);
        return 1;
    }

    printf("HTML: %s\n", html_path);
    printf("PDF:  %s\n", pdf_path);

    free(template_content);
    free(data_json);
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

static int check_result(int result)
{
    if (result == FA_SUCCESS)
    {
        return 1;
    }

    char buffer[1024] = { 0 };
    if (fa_last_error(buffer, sizeof(buffer)) == FA_SUCCESS)
    {
        fprintf(stderr, "%s\n", buffer);
    }
    else
    {
        fprintf(stderr, "Native call failed. Code: %d\n", result);
    }

    return 0;
}

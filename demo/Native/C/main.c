// 使用 MSVC /utf-8。与 AOT 或 JIT 运行库放在同一目录，使用相同的导入库。
#include "artsreport_runtime.h"
#include <stdio.h>
#include <string.h>

#define CHECK(call) do { status = (call); if (status) goto failed; } while (0)

int main(int argc, char **argv) {
    const char *action = argc == 1 ? "pdf" : argv[1];
    intptr_t report = 0;
    int status = 0;
    char text[8192] = {0};

    if (argc > 2) return 1;
    if (!strcmp(action, "script")) {
        CHECK(ar_execute_script("return 6 * 7;", text, sizeof text));
        puts(text);
        return 0;
    }

    // 两行固定样本。超出示例缓冲区时停止，绝不把截断的 JSON 传入报表。
    FILE *file = fopen("items.json", "rb");
    if (!file) { perror("items.json"); return 1; }
    size_t count = fread(text, 1, sizeof text, file);
    int invalid = ferror(file) || count == sizeof text || memchr(text, 0, count);
    fclose(file);
    if (invalid) { fputs("Invalid items.json\n", stderr); return 1; }

    CHECK(ar_create(&report));
    CHECK(ar_load(report, "hello.artsreport.json"));
    CHECK(ar_register_data(report, "Items", text));
    CHECK(ar_set_parameter(report, "Caption", "销售清单 · C"));

    if (!strcmp(action, "preview")) CHECK(ar_show_dialog(report, NULL, AR_PREVIEW, 0));
    else if (!strcmp(action, "design")) CHECK(ar_show_dialog(report, NULL, AR_DESIGN, AR_DESIGN_SAMPLE));
    else if (!strcmp(action, "print")) CHECK(ar_print(report, NULL, 1));
    else if (!strcmp(action, "pdf") || !strcmp(action, "html")) {
        int pdf = !strcmp(action, "pdf");
        CHECK(ar_prepare(report, 0));
        CHECK(ar_export_prepared(report, pdf ? "sales-c.pdf" : "sales-c.html", pdf ? 1 : 2));
    } else {
        fputs("pdf | html | preview | design | script | print\n", stderr);
        status = 1;
    }
    return ar_destroy(report) ? 2 : status;

failed:
    // 先读错误，释放句柄也会更新线程错误槽。
    if (ar_last_error(text, sizeof text) == 0) fprintf(stderr, "%s\n", text);
    if (report) ar_destroy(report);
    return status;
}

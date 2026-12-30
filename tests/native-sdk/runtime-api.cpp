// Windows x64 真正调用发布库的无界面回归。打印和窗口只检查符号，不发起任何任务。
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>
#include <iterator>
#include "artsreport_runtime.h"

namespace {
namespace fs = std::filesystem;

void Require(bool valid, const std::string& reason) {
    if (!valid) throw std::runtime_error(reason);
}

std::string Utf8(const fs::path& path) {
    const auto value = path.u8string();
    return {value.begin(), value.end()};
}

std::string ReadText(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    Require(stream.good(), "Cannot read " + Utf8(path));
    return {std::istreambuf_iterator<char>(stream), {}};
}

// 由公共头文件推导全部函数类型。两个模式都必须保持同一组符号。
struct Api final {
    HMODULE module;
    explicit Api(const fs::path& path)
        : module(LoadLibraryExW(path.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)) {}

    template<class T> T Bind(const char* name) {
        Require(module != nullptr, "Cannot load ArtsReport.Runtime.dll: " + std::to_string(GetLastError()));
        auto address = GetProcAddress(module, name);
        Require(address != nullptr, std::string("Missing symbol: ") + name);
        return reinterpret_cast<T>(address);
    }

#define BIND(name) decltype(&::name) name = Bind<decltype(&::name)>(#name)
    BIND(ar_capabilities);
    BIND(ar_last_error);
    BIND(ar_create);
    BIND(ar_destroy);
    BIND(ar_load);
    BIND(ar_set_host_key);
    BIND(ar_set_parameter);
    BIND(ar_register_data);
    BIND(ar_prepare);
    BIND(ar_export_prepared);
    BIND(ar_execute_script);
    BIND(ar_dialog);
    BIND(ar_show_dialog);
    BIND(ar_print);
#undef BIND

    std::string LastError() const {
        char detail[8192]{};
        Require(ar_last_error(detail, sizeof(detail)) == 0, "ar_last_error failed");
        return detail;
    }

    void Expect(int actual, int expected, const char* name) const {
        auto detail = LastError();
        Require(actual == expected, std::string(name) + " expected " + std::to_string(expected) +
            ", actual " + std::to_string(actual) + ". " + detail);
        Require(detail.empty() == (expected == 0), std::string(name) + " unexpected diagnostic: " + detail);
    }
};

// 每份报表独占一个句柄，异常时也释放。显式销毁后不再调用析构清理。
struct Session final {
    const Api& api;
    intptr_t id{};
    explicit Session(const Api& value) : api(value) {
        api.Expect(api.ar_create(&id), 0, "create");
        Require(id != 0, "Null report handle");
    }
    Session(const Session&) = delete;
    Session& operator=(const Session&) = delete;
    ~Session() { if (id) api.ar_destroy(id); }
    void CheckDestroy() {
        const auto retired = id;
        id = 0;
        api.Expect(api.ar_destroy(retired), 0, "destroy");
        api.Expect(api.ar_prepare(retired, 0), 1, "prepare on retired handle");
        api.Expect(api.ar_destroy(retired), 1, "duplicate destroy");
    }
};

void CheckBase(const Api& api, const fs::path& output) {
    api.Expect(api.ar_create(nullptr), 1, "null output");
    const auto before = api.LastError();
    char tiny[1] = {'?'};
    Require(api.ar_last_error(tiny, 1) == 3 && tiny[0] == 0 && api.LastError() == before,
            "A short buffer must preserve the diagnostic and contain no partial value");
    Session job(api);
    const auto path = Utf8(output / L"基础模板.artsreport.json");
    const auto html = output / L"基础结果.html";
    const auto destination = Utf8(html);
    api.Expect(api.ar_prepare(job.id, 0), 2, "prepare before load");
    api.Expect(api.ar_load(job.id, path.c_str()), 0, "load static");
    api.Expect(api.ar_register_data(job.id, "Items", "{}"), 1, "non-array rows");
    api.Expect(api.ar_register_data(job.id, "Items", R"([{"Name":"BluePen"},{"Name":"Notebook"}])"), 0, "rows");
    api.Expect(api.ar_set_parameter(job.id, "Caption", "NativeSales"), 0, "set parameter");
    api.Expect(api.ar_prepare(job.id, AR_DESIGN_SAMPLE), 1, "design-only flag");
    api.Expect(api.ar_prepare(job.id, AR_REUSE_TRUSTED_HOST), 1, "reuse without trust");
    api.Expect(api.ar_prepare(job.id, 0), 0, "prepare static");
    api.Expect(api.ar_export_prepared(job.id, destination.c_str(), 99), 1, "bad format");
    api.Expect(api.ar_export_prepared(job.id, destination.c_str(), 2), 0, "export HTML");
    auto content = ReadText(html);
    for (auto marker : {"NativeSales", "BluePen", "Notebook"})
        Require(content.find(marker) != std::string::npos, std::string("Missing static HTML value: ") + marker);
    api.Expect(api.ar_set_parameter(job.id, "Caption", "Changed"), 0, "change parameter");
    const auto oldPage = Utf8(output / L"过期.html");
    api.Expect(api.ar_export_prepared(job.id, oldPage.c_str(), 2), 2, "stale prepared export");
    Require(!fs::exists(output / L"过期.html"), "Unexpected stale file");
    job.CheckDestroy();
    std::cout << "PASS static HTML, UTF-8 paths, handles, errors, invalidation\n";
}

void CheckScript(const Api& api, const fs::path& output, bool scripts) {
    Session job(api);
    const auto path = Utf8(output / L"脚本模板.artsreport.json");
    api.Expect(api.ar_load(job.id, path.c_str()), 0, "load scripted");
    api.Expect(api.ar_register_data(job.id, "Items", R"([{"Name":"Alpha"},{"Name":"Beta"}])"), 0, "script rows");
    api.Expect(api.ar_prepare(job.id, 0), 2, "missing explicit authorization");
    api.Expect(api.ar_prepare(job.id, AR_TRUSTED_SCRIPT | AR_REUSE_TRUSTED_HOST), 1, "missing trust scope");
    if (!scripts) {
        api.Expect(api.ar_prepare(job.id, AR_TRUSTED_SCRIPT), 4, "unavailable script template");
        char result[128]{};
        api.Expect(api.ar_execute_script("return 42;", result, sizeof(result)), 4, "unavailable direct script");
        std::cout << "PASS scripts absent, both calls rejected with code 4\n";
        return;
    }
    api.Expect(api.ar_set_host_key(job.id, "demo-only/runtime-api/1"), 0, "select trust scope");
    api.Expect(api.ar_prepare(job.id, AR_TRUSTED_SCRIPT | AR_REUSE_TRUSTED_HOST), 0, "prepare scripted");
    const auto html = output / L"脚本结果.html";
    const auto destination = Utf8(html);
    api.Expect(api.ar_export_prepared(job.id, destination.c_str(), 2), 0, "export scripted HTML");
    const auto content = ReadText(html);
    for (auto marker : {"Script42-Alpha", "Script42-Beta"})
        Require(content.find(marker) != std::string::npos, std::string("Missing script result: ") + marker);
    api.Expect(api.ar_load(job.id, path.c_str()), 0, "reload scripted");
    api.Expect(api.ar_prepare(job.id, AR_TRUSTED_SCRIPT | AR_REUSE_TRUSTED_HOST), 1, "scope revoked");
    api.Expect(api.ar_prepare(job.id, 0), 2, "authorization revoked");
    std::cout << "PASS trusted event, computed row values, script authorization and scope reset\n";
}
}

int wmain(int argc, wchar_t* argv[]) {
    try {
        Require(argc == 5, "Expected absolute DLL path, output directory, AOT/JIT, With/Without/Auto");
        const Api api(fs::absolute(argv[1]));
        const int flags = api.ar_capabilities();
        const bool scripts = (flags & AR_SCRIPTS) != 0;
        const int mode = _wcsicmp(argv[3], L"AOT") == 0 ? AR_AOT : AR_JIT;
        Require((flags & (AR_AOT | AR_JIT)) == mode, "Unexpected runtime mode: " + api.LastError());
        Require(_wcsicmp(argv[4], L"Auto") == 0 || scripts == (_wcsicmp(argv[4], L"With") == 0),
                "Script capability mismatch");
        std::cout << "Loaded mode=" << (mode == AR_AOT ? "AOT" : "JIT") << " flags=" << flags << "\n";
        CheckBase(api, argv[2]);
        CheckScript(api, argv[2], scripts);
        std::cout << "PASS\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "FAIL " << error.what() << "\n";
        return 1;
    }
}

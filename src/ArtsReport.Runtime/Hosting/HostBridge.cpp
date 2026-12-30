// 只初始化一次兼容的 CoreCLR。使用托管入口的绝对路径，不改变进程工作目录或 DLL 搜索路径。
#include <cstdint>
#include <cstring>
#include <cstdio>
#include <filesystem>
#include <stdexcept>
#include <string>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#if defined(_M_IX86)
// x86 的 stdcall 会修饰符号名，改由链接器定义文件统一导出裸名称。
#define AR_EXPORT
#else
#define AR_EXPORT __declspec(dllexport)
#endif
#define AR_TEXT(x) L##x
#else
#include <dlfcn.h>
#define AR_EXPORT __attribute__((visibility("default")))
#define AR_TEXT(x) x
#endif
#include <nethost.h>
#include <hostfxr.h>
#include <coreclr_delegates.h>
#include "artsreport_runtime.h"

namespace {
namespace fs = std::filesystem;
thread_local char lastFailure[512]{};
int diagnostic(char* buffer, int capacity) noexcept {
    if (!buffer || capacity < 1) return 1;
    const auto size = std::strlen(lastFailure) + 1;
    if (size > static_cast<size_t>(capacity)) { buffer[0] = 0; return 3; }
    std::memcpy(buffer, lastFailure, size);
    return 0;
}
fs::path directory() {
#ifdef _WIN32
    HMODULE module{};
    wchar_t path[32768];
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&directory), &module)) throw std::runtime_error("Cannot locate runtime bridge");
    auto count = GetModuleFileNameW(module, path, 32768);
    if (!count || count >= 32768) throw std::runtime_error("Invalid runtime bridge path");
    return fs::path(path).parent_path();
#else
    Dl_info info{};
    if (!dladdr(reinterpret_cast<void*>(&directory), &info)) throw std::runtime_error("Cannot locate runtime bridge");
    return fs::canonical(info.dli_fname).parent_path();
#endif
}
template<class T> T symbol(void* module, const char* name) {
#ifdef _WIN32
    auto value = GetProcAddress(static_cast<HMODULE>(module), name);
#else
    auto value = dlsym(module, name);
#endif
    if (!value) throw std::runtime_error(name);
    return reinterpret_cast<T>(value);
}
void check(int status, const char* operation) {
    if (status < 0) {
        char text[160];
        std::snprintf(text, sizeof(text), "%s failed: 0x%08x", operation, static_cast<unsigned>(status));
        throw std::runtime_error(text);
    }
}
struct Runtime {
    fs::path assembly;
    get_function_pointer_fn getEntry{};
    Runtime() {
        const auto root = directory();
        auto config = root / "ArtsReport.Runtime.Managed.runtimeconfig.json";
        assembly = root / "ArtsReport.Runtime.Managed.dll";
        if (!fs::is_regular_file(config) || !fs::is_regular_file(assembly))
            throw std::runtime_error("Missing ArtsReport.Runtime.Managed.dll or runtimeconfig.json");
        char_t path[32768]{};
        size_t count = 32768;
        check(get_hostfxr_path(path, &count, nullptr), "Find .NET hostfxr (install .NET 8 runtime)");
#ifdef _WIN32
        void* module = LoadLibraryExW(path, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
#else
        void* module = dlopen(path, RTLD_NOW | RTLD_LOCAL);
#endif
        if (!module) throw std::runtime_error("Cannot load hostfxr");
        auto init = symbol<hostfxr_initialize_for_dotnet_command_line_fn>(module, "hostfxr_initialize_for_dotnet_command_line");
        auto get = symbol<hostfxr_get_runtime_delegate_fn>(module, "hostfxr_get_runtime_delegate");
        auto close = symbol<hostfxr_close_fn>(module, "hostfxr_close");
        hostfxr_handle context{};
        // 按 .deps.json 初始化框架依赖，优先采用组件携带的较新 BCL 版本。
        const char_t* args[]{assembly.c_str()};
        int status = init(1, args, nullptr, &context);
        if (status < 0 && context) close(context);
        check(status, "Initialize .NET runtime");
        if (!context) throw std::runtime_error("hostfxr did not return a context");
        void* loader{};
        void* resolver{};
        status = get(context, hdt_load_assembly, &loader);
        if (status >= 0) status = get(context, hdt_get_function_pointer, &resolver);
        close(context);
        check(status, "Get .NET 8 component loader");
        if (!loader || !resolver) throw std::runtime_error("Runtime loader is null");
        // 与 Roslyn 生成的程序集共享默认加载上下文，避免脚本契约类型被加载两次。
        check(reinterpret_cast<load_assembly_fn>(loader)(assembly.c_str(), nullptr, nullptr), "Load managed runtime");
        getEntry = reinterpret_cast<get_function_pointer_fn>(resolver);
    }
};
void* resolve(const char_t* method) {
    static Runtime runtime;
    void* result{};
    check(runtime.getEntry(AR_TEXT("ArtsReport.Runtime.Interop.RuntimeExports, ArtsReport.Runtime.Managed"),
        method, UNMANAGEDCALLERSONLY_METHOD, nullptr, nullptr, &result), "Resolve managed API");
    if (!result) throw std::runtime_error("Null managed entry point");
    return result;
}
} // namespace

// 函数局部静态值保证并发首次绑定安全，加载失败由同一线程上的 ar_last_error 取回。
#define AR_BIND(api, method, failure) \
    decltype(&api) call{}; \
    try { \
        if (std::strcmp(#api, "ar_last_error") == 0 && lastFailure[0]) return failure; \
        lastFailure[0] = 0; \
        static auto entry = reinterpret_cast<decltype(&api)>(resolve(method)); \
        call = entry; \
    } catch (const std::exception& e) { \
        std::snprintf(lastFailure, sizeof(lastFailure), "%s: %s", #api, e.what()); return failure; \
    } catch (...) { \
        std::snprintf(lastFailure, sizeof(lastFailure), "%s: runtime error", #api); return failure; \
    }

extern "C" AR_EXPORT int AR_CALL ar_capabilities(void) {
    AR_BIND(ar_capabilities, AR_TEXT("Capabilities"), 0);
    return call();
}

extern "C" AR_EXPORT int AR_CALL ar_last_error(char* buffer, int capacity) {
    AR_BIND(ar_last_error, AR_TEXT("LastError"), diagnostic(buffer, capacity));
    return call(buffer, capacity);
}

extern "C" AR_EXPORT int AR_CALL ar_execute_script(const char* script, char* buffer, int capacity) {
    AR_BIND(ar_execute_script, AR_TEXT("ExecuteScript"), 2);
    return call(script, buffer, capacity);
}

extern "C" AR_EXPORT int AR_CALL ar_dialog(void* owner, int mode, const char* path, const char* items, int flags) {
    AR_BIND(ar_dialog, AR_TEXT("Dialog"), 2);
    return call(owner, mode, path, items, flags);
}

extern "C" AR_EXPORT int AR_CALL ar_create(intptr_t* output) {
    AR_BIND(ar_create, AR_TEXT("Create"), 2);
    return call(output);
}

extern "C" AR_EXPORT int AR_CALL ar_destroy(intptr_t id) {
    AR_BIND(ar_destroy, AR_TEXT("Destroy"), 2);
    return call(id);
}

extern "C" AR_EXPORT int AR_CALL ar_load(intptr_t id, const char* path) {
    AR_BIND(ar_load, AR_TEXT("Load"), 2);
    return call(id, path);
}

extern "C" AR_EXPORT int AR_CALL ar_register_data(intptr_t id, const char* name, const char* rows) {
    AR_BIND(ar_register_data, AR_TEXT("RegisterData"), 2);
    return call(id, name, rows);
}

extern "C" AR_EXPORT int AR_CALL ar_set_parameter(intptr_t id, const char* name, const char* value) {
    AR_BIND(ar_set_parameter, AR_TEXT("SetParameter"), 2);
    return call(id, name, value);
}

extern "C" AR_EXPORT int AR_CALL ar_set_host_key(intptr_t id, const char* key) {
    AR_BIND(ar_set_host_key, AR_TEXT("SetHostKey"), 2);
    return call(id, key);
}

extern "C" AR_EXPORT int AR_CALL ar_prepare(intptr_t id, int flags) {
    AR_BIND(ar_prepare, AR_TEXT("Prepare"), 2);
    return call(id, flags);
}

extern "C" AR_EXPORT int AR_CALL ar_show_dialog(intptr_t id, void* owner, int mode, int flags) {
    AR_BIND(ar_show_dialog, AR_TEXT("ShowDialog"), 2);
    return call(id, owner, mode, flags);
}

extern "C" AR_EXPORT int AR_CALL ar_export_prepared(intptr_t id, const char* path, int format) {
    AR_BIND(ar_export_prepared, AR_TEXT("ExportPrepared"), 2);
    return call(id, path, format);
}
extern "C" AR_EXPORT int AR_CALL ar_print(intptr_t id, const char* printer, int copies) {
    AR_BIND(ar_print, AR_TEXT("Print"), 2);
    return call(id, printer, copies);
}

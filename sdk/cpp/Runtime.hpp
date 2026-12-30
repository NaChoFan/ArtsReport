#pragma once
#include "Report.hpp"
#include "../c/include/artsreport_runtime.h"
#include <array>
#include <cstring>
#include <stdexcept>

namespace artsreport {
// 对一个确定的部署目录绑定一次。新库存在却不兼容时报告错误，不能悄悄启动旧宿主。
class Runtime final {
public:
    explicit Runtime(const std::filesystem::path& directory) {
        const auto path = std::filesystem::absolute(directory) / L"ArtsReport.Runtime.dll";
        if (!std::filesystem::exists(path)) return;
        // Native AOT 运行时不支持卸载，模块句柄在进程内保持有效。
        HMODULE module = LoadLibraryExW(path.c_str(), nullptr,
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
        if (!module) throw std::runtime_error("无法加载 ArtsReport.Runtime.dll，Windows 错误码 " + std::to_string(GetLastError()));
        module_ = module;
        lastError_ = Bind<decltype(lastError_)>(module, "ar_last_error");
        capabilities_ = Bind<decltype(capabilities_)>(module, "ar_capabilities");
        dialog_ = Bind<decltype(dialog_)>(module, "ar_dialog");
        execute_ = Bind<decltype(execute_)>(module, "ar_execute_script");
    }

    // 当前宿主进程从可执行文件所在目录选择一个运行时。
    static const Runtime& Current() {
        static const Runtime instance([] {
            wchar_t exe[32768]{};
            const DWORD length = GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
            if (!length || length >= ARRAYSIZE(exe)) throw std::runtime_error("无法确定程序目录。");
            return std::filesystem::path(exe).parent_path();
        }());
        return instance;
    }

    bool Installed() const noexcept { return capabilities_ != nullptr; }

    int Capabilities() const {
        if (!Installed()) throw std::runtime_error("当前目录缺少 ArtsReport.Runtime.dll。");
        const int features = capabilities_();
        if (features <= 0) Check(features ? features : 2);
        return features;
    }

    // 主窗口由原生调用线程持有。示例只对有权查看的行启用设计预览，模板不自动获得脚本权限。
    void ShowDialog(HWND owner, ar_dialog_mode mode, const std::filesystem::path& path,
                    const char* items = nullptr) const {
        if (!(Capabilities() & AR_DESKTOP)) throw std::runtime_error("当前发布未安装桌面窗口组件。");
        const int flags = mode == AR_DESIGN && items ? AR_DESIGN_SAMPLE : 0;
        const auto file = Utf8(std::filesystem::absolute(path).wstring());
        Check(dialog_(owner, mode, file.c_str(), items, flags));
    }

    // 仅传入调用方明确审核的代码，缓冲区不足时不自动重放有副作用的脚本。
    std::string ExecuteScript(const std::string& source) const {
        if (!(Capabilities() & AR_SCRIPTS)) throw std::runtime_error("当前发布未安装脚本组件。");
        if (source.find('\0') != std::string::npos) throw std::invalid_argument("脚本含有零字节。");
        std::array<char, 65536> result{};
        Check(execute_(source.c_str(), result.data(), static_cast<int>(result.size())));
        if (!std::memchr(result.data(), 0, result.size())) throw std::runtime_error("脚本结果没有结束符。");
        return result.data();
    }

    // 每个会话独占一个报表句柄，默认不开启模板脚本。
    class Session;
    Session Create() const;

    void Print(const std::filesystem::path& path, const char* items, const std::wstring& printer = L"") const;

private:
    HMODULE module_{};
    decltype(&ar_capabilities) capabilities_{};
    decltype(&ar_last_error) lastError_{};
    decltype(&ar_execute_script) execute_{};
    decltype(&ar_dialog) dialog_{};

    template<typename T> static T Bind(HMODULE module, const char* name) {
        auto function = GetProcAddress(module, name);
        if (!function) throw std::runtime_error(std::string("缺少运行时入口 ") + name);
        return reinterpret_cast<T>(function);
    }

    void Check(int code) const {
        if (!code) return;
        std::array<char, 65536> error{};
        if (lastError_(error.data(), static_cast<int>(error.size())) == 0 && error[0] &&
            std::memchr(error.data(), 0, error.size())) throw std::runtime_error(error.data());
        throw std::runtime_error("报表运行时错误码 " + std::to_string(code));
    }
};

// 会话持有已固定的模块和函数指针副本，允许调用方先释放 Runtime 对象。
class Runtime::Session final {
    Runtime runtime_;
    intptr_t handle_{};
    decltype(&ar_destroy) destroy_{};

    template<typename F, typename... Args>
    void Call(const char* symbol, Args... args) const {
        runtime_.Check(Bind<F>(runtime_.module_, symbol)(handle_, args...));
    }

public:
    explicit Session(const Runtime& runtime) : runtime_(runtime) {
        if (!runtime_.Installed()) throw std::runtime_error("当前目录缺少 ArtsReport.Runtime.dll。");
        destroy_ = Bind<decltype(&ar_destroy)>(runtime_.module_, "ar_destroy");
        runtime_.Check(Bind<decltype(&ar_create)>(runtime_.module_, "ar_create")(&handle_));
    }
    Session(const Session&) = delete;
    Session& operator=(const Session&) = delete;
    ~Session() { Close(); }

    // 析构时自动释放。若要检查释放状态，可提前显式关闭。
    int Close() noexcept {
        const auto handle = handle_;
        handle_ = 0;
        return handle ? destroy_(handle) : 0;
    }

    void Load(const std::filesystem::path& path) {
        const auto file = Utf8(std::filesystem::absolute(path).wstring());
        Call<decltype(&ar_load)>("ar_load", file.c_str());
    }
    void RegisterData(const char* name, const char* rows) {
        Call<decltype(&ar_register_data)>("ar_register_data", name, rows);
    }
    void SetParameter(const char* name, const char* value) {
        Call<decltype(&ar_set_parameter)>("ar_set_parameter", name, value);
    }
    // 设置范围不授予执行权。仅可信模板可同时传入 AR_TRUSTED_SCRIPT | AR_REUSE_TRUSTED_HOST。
    void SetHostKey(const char* scope) {
        Call<decltype(&ar_set_host_key)>("ar_set_host_key", scope);
    }
    void Prepare(int flags = 0) {
        Call<decltype(&ar_prepare)>("ar_prepare", flags);
    }
    void ShowDialog(HWND owner, ar_dialog_mode mode, int flags = 0) {
        Call<decltype(&ar_show_dialog)>("ar_show_dialog", owner, mode, flags);
    }
    void ExportPrepared(const std::filesystem::path& path, int format) const {
        const auto file = Utf8(std::filesystem::absolute(path).wstring());
        Call<decltype(&ar_export_prepared)>("ar_export_prepared", file.c_str(), format);
    }
    void Print(const std::wstring& printer = L"", int copies = 1) {
        const auto queue = Utf8(printer);
        Call<decltype(&ar_print)>("ar_print", queue.empty() ? nullptr : queue.c_str(), copies);
    }
};

inline Runtime::Session Runtime::Create() const { return Session(*this); }

// 仅显式提交打印，队列为空时由模板和系统选择目标，不授权脚本。
inline void Runtime::Print(const std::filesystem::path& path, const char* items, const std::wstring& printer) const {
    auto report = Create();
    report.Load(path);
    if (items) report.RegisterData("Items", items);
    report.Print(printer);
    if (report.Close()) throw std::runtime_error("已提交打印，释放句柄失败，请勿重复提交。");
}
}

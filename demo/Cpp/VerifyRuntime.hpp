#pragma once
#include "Runtime.hpp"
#include <charconv>
#include <fstream>
#include <winrt/base.h>

// 验收和按钮共用实际窗口调用。由外部测试器观察所有者、页面内容并关窗，不向打印机发送任务。
inline bool VerifyRuntime(HWND owner, const std::filesystem::path& directory,
                          void (*preview)(HWND), void (*design)(HWND)) {
    std::ofstream log(directory / "runtime-check.txt", std::ios::trunc);
    if (!log) return false;
    try {
        const auto app = GetCurrentProcessId();
        log << "appPid=" << app << std::endl;
        const auto& runtime = artsreport::Runtime::Current();
        const auto mode = runtime.Capabilities() & (AR_AOT | AR_JIT);
        if (mode != AR_AOT && mode != AR_JIT) throw std::runtime_error("无法判断运行时模式。");
        log << "mode=" << (mode == AR_AOT ? "AOT" : "JIT") << std::endl;
        const auto text = runtime.ExecuteScript("return System.Environment.ProcessId;");
        log << "scriptPid=" << text << std::endl;
        DWORD pid{};
        const char* end = text.data() + text.size();
        auto parse = std::from_chars(text.data(), end, pid);
        if (parse.ec != std::errc{} || parse.ptr != end || !pid || (app == pid) != (mode == AR_JIT))
            throw std::runtime_error("脚本进程与运行时模式不符。");
        log << "preview=started" << std::endl;
        preview(owner);
        if (!IsWindowEnabled(owner)) throw std::runtime_error("预览关闭后主窗口仍被禁用。");
        log << "preview=completed\ndesign=started" << std::endl;
        design(owner);
        if (!IsWindowEnabled(owner)) throw std::runtime_error("设计关闭后主窗口仍被禁用。");
        log << "design=completed\nPASS" << std::endl;
        return log.good();
    } catch (const winrt::hresult_error& e) {
        log << "FAIL " << winrt::to_string(e.message()) << std::endl;
    } catch (const std::exception& e) {
        log << "FAIL " << e.what() << std::endl;
    }
    return false;
}

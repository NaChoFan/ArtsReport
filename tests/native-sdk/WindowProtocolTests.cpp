#include "Report.hpp"
#include <winrt/Windows.Foundation.h>
#include <chrono>
#include <iostream>

namespace artsreport {
struct ProductWindowTestAccess {
    static void Configure(Report& report, const std::filesystem::path& host) {
        report.designer_ = host;
        report.fileName_ = "large.artsreport.json";
        report.content_ = std::string(256 * 1024, 'x');
    }
    static const std::string& Content(const Report& report) { return report.content_; }
};
}
int wmain(int argc, wchar_t** argv) {
    if (argc != 3) return 2;
    winrt::init_apartment(winrt::apartment_type::multi_threaded);
    try {
        int checks = 0;
        for (const wchar_t* name : {L"not-reading", L"late-eof", L"early-exit", L"broken", L"ready-only", L"duplicate-final", L"exit-mismatch", L"saved-failed", L"saved-unavailable", L"saved-canceled"}) {
            artsreport::Report report(argv[1]);
            artsreport::ProductWindowTestAccess::Configure(report, std::filesystem::path(argv[2]) / name / L"FakeHost.exe");
            auto start = std::chrono::steady_clock::now(); bool failed = false, jsonFailure = false; std::string failureDetail;
            try { report.Design(); }
            catch (const winrt::hresult_error& error) {
                failed = true; jsonFailure = true;
                failureDetail = artsreport::Utf8(std::wstring(error.message()));
            }
            catch (const std::exception& error) { failed = true; failureDetail = error.what(); }
            catch (...) { failed = true; failureDetail = "non-standard exception"; }
            std::wstring mode(name);
            const auto& content = artsreport::ProductWindowTestAccess::Content(report);
            auto elapsed = std::chrono::steady_clock::now() - start;
            // 仅输出合成场景名、错误和长度，不输出模板正文；失败不能只剩一句generic regression failed。
            auto require = [&](bool condition, const char* message) {
                if (condition) return;
                std::cerr << artsreport::Utf8(mode) << ": " << message << "; elapsedMs="
                    << std::chrono::duration_cast<std::chrono::milliseconds>(elapsed).count()
                    << "; contentBytes=" << content.size() << "; sdkError=" << failureDetail << '\n';
                throw std::runtime_error(message);
            };
            require(failed == (mode != L"saved-canceled"), "产品最终状态错误");
            require(elapsed <= std::chrono::seconds(3), "管道故障未有界返回");
            // 不能把启动/输入超时当成已命中重复终态、退出码冲突或保存后清理失败。
            if (mode == L"duplicate-final") require(failureDetail == "产品窗口重复返回结束结果", "未触达重复终态校验");
            if (mode == L"exit-mismatch" || mode == L"ready-only")
                require(failureDetail == "产品结束回执与进程状态不一致", "未触达最终状态/退出码校验");
            if (mode == L"broken") require(jsonFailure, "未触达损坏JSON解析");
            if (mode == L"saved-failed") require(failureDetail == "cleanup failure", "未收到保存后真实失败原因");
            if (mode == L"saved-unavailable")
                require(failureDetail.find("当前SDK模板已失效") != std::string::npos, "未明确拒绝失效模板继续使用");
            if (mode != L"saved-failed" && mode != L"saved-canceled" && mode != L"saved-unavailable")
                require(content == std::string(256 * 1024, 'x'), "未保存的通信故障改变了调用方模板");
            require((mode != L"saved-failed" && mode != L"saved-canceled") || content == "accepted", "已保存模板在失败/取消后丢失");
            require(mode != L"saved-unavailable" || content.empty(), "无法回传模板时仍允许使用旧模板");
            std::wcout << name << L": PASS\n"; checks++;
        }
        std::cout << "PASS: " << checks << " product pipe failure scenarios; no UI or print.\n";
        return 0;
    } catch (...) { std::cerr << "Product window pipe regression failed.\n"; return 1; }
}

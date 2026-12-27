#include <windows.h>
#include <filesystem>
#include <string>

// 故障替身只用于后台管道测试，不加载引擎、打开窗口或访问设备。
int wmain(int argc, wchar_t** argv) {
    if (argc > 1 && std::wstring(argv[1]) == L"--hold") { Sleep(1500); return 0; }
    wchar_t path[32768]{}; GetModuleFileNameW(nullptr, path, 32768);
    std::wstring mode = std::filesystem::path(path).parent_path().filename().wstring();
    if (mode == L"not-reading") { Sleep(10000); return 0; }
    if (mode == L"early-exit") return 1;
    HANDLE input = GetStdHandle(STD_INPUT_HANDLE), output = GetStdHandle(STD_OUTPUT_HANDLE);
    // 正式Host使用BufferedStream。非故障分支也按块排空，避免256KiB被拆成26万次系统调用，
    // 令400ms测试期限测成机器吞吐而不是SDK超时；not-reading仍在上方完全不读取。
    char buffer[8192]; DWORD read{}; bool requestFinished = false;
    while (!requestFinished && ReadFile(input, buffer, sizeof(buffer), &read, nullptr) && read) {
        for (DWORD index = 0; index < read; ++index) if (buffer[index] == '\n') { requestFinished = true; break; }
    }
    std::string frame = "{\"version\":1,\"state\":\"completed\",\"saved\":false}\n";
    int code = 0;
    if (mode == L"broken") frame = "broken\n";
    if (mode == L"ready-only") frame = "{\"version\":1,\"state\":\"ready\"}\n";
    if (mode == L"duplicate-final") frame += frame;
    if (mode == L"exit-mismatch") code = 1;
    if (mode == L"saved-failed" || mode == L"saved-canceled") {
        code = mode == L"saved-failed" ? 1 : 3;
        frame = std::string("{\"version\":1,\"state\":\"") + (code == 1 ? "failed" : "canceled") +
            "\",\"saved\":true,\"templateFileName\":\"report.artsreport.json\",\"template\":\"accepted\",\"templateUnavailable\":false,\"error\":\"cleanup failure\"}\n";
    }
    if (mode == L"saved-unavailable") {
        code = 1; frame = "{\"version\":1,\"state\":\"failed\",\"saved\":true,\"templateUnavailable\":true,\"error\":\"response limit\"}\n";
    }
    DWORD written{}; WriteFile(output, frame.data(), static_cast<DWORD>(frame.size()), &written, nullptr);
    if (mode == L"late-eof") {
        STARTUPINFOW startup{}; startup.cb = sizeof(startup); startup.dwFlags = STARTF_USESTDHANDLES;
        startup.hStdInput = input; startup.hStdOutput = output; startup.hStdError = GetStdHandle(STD_ERROR_HANDLE);
        PROCESS_INFORMATION child{}; std::wstring command = L"\"" + std::wstring(path) + L"\" --hold";
        if (!CreateProcessW(path, command.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &child)) return 1;
        CloseHandle(child.hThread); CloseHandle(child.hProcess);
    }
    return code;
}

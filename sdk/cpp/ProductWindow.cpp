#include "Report.hpp"
#include <winrt/Windows.Data.Json.h>
#include <string_view>
#include <vector>
#include <stdexcept>

#ifndef ARTSREPORT_WINDOW_STARTUP_MS
#define ARTSREPORT_WINDOW_STARTUP_MS 120000
#endif
#ifndef ARTSREPORT_WINDOW_DRAIN_MS
#define ARTSREPORT_WINDOW_DRAIN_MS 3000
#endif
#ifndef ARTSREPORT_WINDOW_CANCEL_MS
#define ARTSREPORT_WINDOW_CANCEL_MS 10000
#endif
using namespace winrt::Windows::Data::Json;
namespace artsreport {
namespace {
// 仅本对象拥有的管道/进程句柄会被释放；不操作用户已有窗口或进程。
struct Handle {
    HANDLE value{};
    explicit Handle(HANDLE handle = nullptr) : value(handle) {}
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;
};
std::string Quote(const std::string& text) {
    auto value = JsonValue::CreateStringValue(Wide(text));
    return Utf8(std::wstring(value.Stringify()));
}

// 父端使用重叠I/O，启动超时同时覆盖输入写入和输出读取，不在UI线程阻塞WriteFile。
struct AsyncIo {
    OVERLAPPED operation{};
    bool pending{};
    AsyncIo() { operation.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr); if (!operation.hEvent) throw std::runtime_error("创建管道事件失败"); }
    ~AsyncIo() { CloseHandle(operation.hEvent); }
    void Cancel(HANDLE pipe) {
        if (pending) { CancelIoEx(pipe, &operation); DWORD count{}; GetOverlappedResult(pipe, &operation, &count, TRUE); pending = false; }
    }
};
void Channel(Handle& parent, Handle& child, bool input) {
    GUID id{}; if (FAILED(CoCreateGuid(&id))) throw std::runtime_error("创建管道标识失败");
    wchar_t guid[40]{}; StringFromGUID2(id, guid, 40);
    std::wstring name = std::wstring(L"\\\\.\\pipe\\ArtsReport-") + guid;
    parent.value = CreateNamedPipeW(name.c_str(), (input ? PIPE_ACCESS_OUTBOUND : PIPE_ACCESS_INBOUND) |
        FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_TYPE_BYTE | PIPE_REJECT_REMOTE_CLIENTS, 1, 65536, 65536, 0, nullptr);
    if (parent.value == INVALID_HANDLE_VALUE) throw std::runtime_error("创建产品管道失败");
    SECURITY_ATTRIBUTES security{sizeof(security), nullptr, TRUE};
    child.value = CreateFileW(name.c_str(), input ? GENERIC_READ : GENERIC_WRITE, 0, &security, OPEN_EXISTING, 0, nullptr);
    if (child.value == INVALID_HANDLE_VALUE) throw std::runtime_error("连接产品管道失败");
    // 本进程已连接子端，此时服务端Connect返回PIPE_CONNECTED。
    AsyncIo connect;
    if (!ConnectNamedPipe(parent.value, &connect.operation) && GetLastError() != ERROR_PIPE_CONNECTED)
        throw std::runtime_error("确认产品管道连接失败");
}

}


std::string Report::CallWindow(const wchar_t* mode, bool useDataForDesigner) const {
    if (!std::filesystem::is_regular_file(designer_)) throw std::runtime_error("缺少正式产品 DesktopHost，请完整部署产品目录");
    // 数据按 JSON 原文嵌入。先确认它是独立的值，避免记录越过 data 节点写入预览授权字段。
    const bool designing = std::wstring_view(mode) == L"--design-stdin";
    if (designing) (void)JsonValue::Parse(Wide(data_));
    std::string request = "{\"version\":1,\"data\":{\"Items\":" + data_ + "},\"parameters\":{";
    bool first = true;
    for (const auto& [name, value] : parameters_) { if (!first) request += ','; first = false; request += Quote(name) + ':' + Quote(value); }
    request += '}';
    if (!content_.empty()) request += ",\"templateFileName\":" + Quote(fileName_) + ",\"template\":" + Quote(content_);
    if (designing) {
        if (useDataForDesigner) request += ",\"useDataForDesigner\":true";
        wchar_t exe[32768]{};GetModuleFileNameW(nullptr,exe,32768);
        auto target=sourcePath_.empty()?std::filesystem::path(exe).parent_path()/"ReportTemp"/(temporary_.filename().wstring()+L".artsreport.json"):sourcePath_;
        request+=",\"savePath\":"+Quote(Utf8(target.wstring()));
    }
    request += "}\n";
    constexpr size_t maximum = 16 * 1024 * 1024;
    if (request.size() - 1 > maximum) throw std::runtime_error("产品窗口请求超过16MiB限制");
    Handle inputWrite, inputRead, outputRead, outputWrite;
    Channel(inputWrite, inputRead, true); Channel(outputRead, outputWrite, false);
    SECURITY_ATTRIBUTES security{sizeof(security), nullptr, TRUE};
    Handle diagnostics(CreateFileW(L"NUL", GENERIC_WRITE, FILE_SHARE_WRITE | FILE_SHARE_READ, &security, OPEN_EXISTING, 0, nullptr));
    if (diagnostics.value == INVALID_HANDLE_VALUE) throw std::runtime_error("创建产品诊断通道失败");
    SIZE_T bytes{}; InitializeProcThreadAttributeList(nullptr, 1, 0, &bytes);
    std::vector<unsigned char> attributes(bytes);
    auto list = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(attributes.data());
    if (!InitializeProcThreadAttributeList(list, 1, 0, &bytes)) throw std::runtime_error("初始化产品进程句柄列表失败");
    struct Attributes { LPPROC_THREAD_ATTRIBUTE_LIST value; ~Attributes() { DeleteProcThreadAttributeList(value); } } cleanup{list};
    HANDLE inherited[] = {inputRead.value, outputWrite.value, diagnostics.value};
    if (!UpdateProcThreadAttribute(list, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, inherited, sizeof(inherited), nullptr, nullptr)) throw std::runtime_error("设置产品进程句柄列表失败");
    STARTUPINFOEXW startup{}; startup.StartupInfo.cb = sizeof(startup); startup.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    startup.StartupInfo.hStdInput = inputRead.value; startup.StartupInfo.hStdOutput = outputWrite.value; startup.StartupInfo.hStdError = diagnostics.value; startup.lpAttributeList = list;
    std::wstring command = L"\"" + designer_.wstring() + L"\" " + mode;
    PROCESS_INFORMATION info{};
    if (!CreateProcessW(designer_.c_str(), command.data(), nullptr, nullptr, TRUE, EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW,
        nullptr, designer_.parent_path().c_str(), &startup.StartupInfo, &info)) throw std::runtime_error("无法启动产品自带窗口");
    Handle process(info.hProcess), thread(info.hThread);
    CloseHandle(inputRead.value); inputRead.value = nullptr; CloseHandle(outputWrite.value); outputWrite.value = nullptr;
    AsyncIo reading, writing;
    std::vector<std::string> frames; std::string frame, outgoing = request;
    char buffer[8192]; size_t writeOffset{};
    bool eof = false, ready = false, invalid = false, quit = false, cancelSent = false, timedOut = false, exited = false, inputDone = false;
    ULONGLONG start = GetTickCount64(), canceledAt{}, exitedAt{};
    auto beginRead = [&] {
        ResetEvent(reading.operation.hEvent); reading.pending = true;
        if (!ReadFile(outputRead.value, buffer, sizeof(buffer), nullptr, &reading.operation) && GetLastError() != ERROR_IO_PENDING) {
            DWORD error = GetLastError(); reading.pending = false;
            if (error == ERROR_BROKEN_PIPE) eof = true; else invalid = true;
        }
    };
    auto beginWrite = [&] {
        ResetEvent(writing.operation.hEvent); writing.pending = true;
        if (!WriteFile(inputWrite.value, outgoing.data() + writeOffset, static_cast<DWORD>(outgoing.size() - writeOffset), nullptr, &writing.operation) && GetLastError() != ERROR_IO_PENDING) {
            writing.pending = false; invalid = true;
        }
    };
    auto consume = [&](DWORD count) {
        for (DWORD i = 0; i < count; ++i) {
            if (buffer[i] == '\n') {
                if (frames.size() >= 2) throw std::runtime_error("产品返回过多响应帧");
                auto parsed = JsonObject::Parse(Wide(frame));
                if (parsed.GetNamedNumber(L"version") != 1) throw std::runtime_error("产品协议版本不符");
                if (parsed.GetNamedString(L"state") == L"ready") ready = true;
                frames.push_back(std::move(frame)); frame.clear();
            } else { if (frame.size() >= maximum) throw std::runtime_error("产品响应超限"); frame += buffer[i]; }
        }
    };
    beginRead(); beginWrite();
    try {
        while (true) {
            DWORD count{};
            if (writing.pending && GetOverlappedResult(inputWrite.value, &writing.operation, &count, FALSE)) {
                writing.pending = false; writeOffset += count;
                if (writeOffset < outgoing.size()) beginWrite(); else inputDone = true;
            } else if (writing.pending && GetLastError() != ERROR_IO_INCOMPLETE) { writing.pending = false; invalid = true; }
            if (reading.pending && GetOverlappedResult(outputRead.value, &reading.operation, &count, FALSE)) {
                reading.pending = false; if (!count) eof = true; else { consume(count); beginRead(); }
            } else if (reading.pending && GetLastError() != ERROR_IO_INCOMPLETE) {
                DWORD error = GetLastError(); reading.pending = false; eof = error == ERROR_BROKEN_PIPE; if (!eof) invalid = true;
            }
            if (!exited && WaitForSingleObject(info.hProcess, 0) == WAIT_OBJECT_0) { exited = true; exitedAt = GetTickCount64(); }
            if (exited && eof) break;
            if (exited && GetTickCount64() - exitedAt > ARTSREPORT_WINDOW_DRAIN_MS) { invalid = true; break; }
            MSG message{};
            while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) {
                if (message.message == WM_QUIT) { quit = true; continue; } TranslateMessage(&message); DispatchMessageW(&message);
            }
            bool startupExpired = !ready && GetTickCount64() - start > ARTSREPORT_WINDOW_STARTUP_MS;
            if (!cancelSent && (quit || invalid || startupExpired)) {
                timedOut = startupExpired; cancelSent = true; canceledAt = GetTickCount64();
                if (inputDone && !writing.pending && !exited) {
                    outgoing = "{\"version\":1,\"command\":\"cancel\"}\n"; writeOffset = 0; inputDone = false; beginWrite();
                } else if (!inputDone && !exited) { TerminateProcess(info.hProcess, 1); }
            }
            if (cancelSent && !exited && GetTickCount64() - canceledAt > ARTSREPORT_WINDOW_CANCEL_MS) TerminateProcess(info.hProcess, 1);
            HANDLE events[3]{};DWORD eventCount=0;
            if(!exited)events[eventCount++]=info.hProcess;
            if(reading.pending)events[eventCount++]=reading.operation.hEvent;
            if(writing.pending)events[eventCount++]=writing.operation.hEvent;
            MsgWaitForMultipleObjects(eventCount, events, FALSE, 20, QS_ALLINPUT);
        }
    } catch (...) {
        TerminateProcess(info.hProcess, 1); WaitForSingleObject(info.hProcess, INFINITE);
        reading.Cancel(outputRead.value); writing.Cancel(inputWrite.value); throw;
    }
    // 取消的是本次私有重叠操作；不存在无法有界结束的reader.join或同步WriteFile。
    reading.Cancel(outputRead.value); writing.Cancel(inputWrite.value);
    if (quit) PostQuitMessage(0);
    DWORD code{}; if (!GetExitCodeProcess(info.hProcess, &code)) throw std::runtime_error("产品退出状态读取失败");
    if (invalid || timedOut || !eof || !frame.empty() || frames.empty()) throw std::runtime_error("产品窗口未返回完整有效结果");
    if (frames.size() == 2 && JsonObject::Parse(Wide(frames[0])).GetNamedString(L"state") != L"ready") throw std::runtime_error("产品窗口重复返回结束结果");
    auto result = JsonObject::Parse(Wide(frames.back())); auto state = result.GetNamedString(L"state");
    if (!((state == L"completed" && code == 0) || (state == L"canceled" && code == 3) || (state == L"failed" && code == 1))) throw std::runtime_error("产品结束回执与进程状态不一致");
    return frames.back();
}

void Report::Show() {
    auto result = JsonObject::Parse(Wide(CallWindow(L"--show-stdin")));
    if(result.GetNamedString(L"state")==L"failed") throw std::runtime_error(Utf8(std::wstring(result.GetNamedString(L"error"))));
}
void Report::Design() {
    DesignCore(false);
}
void Report::DesignWithPreviewData() {
    DesignCore(true);
}
// 两种设计调用共用相同的文件授权与保存回执处理。预览授权只属于这一次请求。
void Report::DesignCore(bool useDataForDesigner) {
    auto result = JsonObject::Parse(Wide(CallWindow(L"--design-stdin", useDataForDesigner)));
    // 未保存关闭、初始化失败和丢弃草稿均不能覆盖调用方模板。
    if (result.GetNamedBoolean(L"saved")) {
        auto savedPath=result.GetNamedString(L"filePath",L"");if(!savedPath.empty())sourcePath_=std::wstring(savedPath);
        if(result.GetNamedBoolean(L"templateUnavailable",false)) {
            content_.clear();fileName_.clear();
            throw std::runtime_error("产品已保存设计，但无法完整回传；当前SDK模板已失效，请重新加载后继续。");
        }
        std::string content = Utf8(std::wstring(result.GetNamedString(L"template")));
        std::string name = Utf8(std::wstring(result.GetNamedString(L"templateFileName")));
        if (content.empty() || name != "report.artsreport.json") throw std::runtime_error("产品保存回执缺少有效模板");
        content_ = std::move(content); fileName_ = std::move(name);
    }
    if(result.GetNamedString(L"state")==L"failed") throw std::runtime_error(Utf8(std::wstring(result.GetNamedString(L"error"))));
}
void Report::VerifyWindowProtocol() {
    auto result = JsonObject::Parse(Wide(CallWindow(L"--verify-stdin")));
    std::wstring html(result.GetNamedString(L"html"));
    if (html.find(L"C++验收客户") == std::wstring::npos || html.find(L"C++示例商品") == std::wstring::npos ||
        result.GetNamedNumber(L"pdfBytes") < 5 || result.GetNamedNumber(L"pngBytes") < 8 || result.GetNamedNumber(L"pages") < 1)
        throw std::runtime_error("产品协议实际模板/数据/参数或渲染验证失败");
}
}

#include "Report.hpp"
#include "VerifyRuntime.hpp"
#include "resource.h"
#include <commdlg.h>
#include <stdexcept>
#include <string_view>
#include <winrt/base.h>

namespace fs = std::filesystem;
using artsreport::Report;

namespace {
fs::path library;
fs::path salesTemplate;
fs::path selectedFile;
bool verifyRuntime = false;
bool busy = false;
constexpr UINT VerifyMessage = WM_APP + 121;

// C++ SDK 把这个 UTF-8 数组绑定到模板的 Items 表。相邻字符串拼接后不含协议分帧用的换行。
constexpr char items[] =
    R"([{"Name":"精装笔记本","Quantity":2,"Amount":30.00},)"
    R"({"Name":"中性签字笔","Quantity":3,"Amount":12.00}])";

/// <summary>选择 JSON、XML 或 FRX 文件。取消时保留当前路径。</summary>
void OnSelectFile(HWND window) {
    wchar_t path[32768]{};
    OPENFILENAMEW picker{sizeof(picker)};
    picker.hwndOwner = window;
    picker.lpstrFilter = L"报表模板 (*.json;*.xml;*.frx)\0*.json;*.xml;*.frx\0";
    picker.lpstrFile = path;
    picker.nMaxFile = ARRAYSIZE(path);
    picker.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;
    if (GetOpenFileNameW(&picker)) {
        selectedFile = path;
        SetDlgItemTextW(window, IDC_FILE_PATH, path);
    } else if (CommDlgExtendedError()) {
        throw std::runtime_error("无法打开文件选择窗口。");
    }
}

/// <summary>编辑当前模板。在设计器中保存时，SDK 按原路径写回文件。</summary>
void OnDesign(HWND window) {
    const auto& runtime = artsreport::Runtime::Current();
    if (runtime.Installed()) {
        runtime.ShowDialog(window, AR_DESIGN, selectedFile, fs::equivalent(selectedFile, salesTemplate) ? items : nullptr);
        return;
    }
    // 兼容仅部署旧 DesktopHost 的示例包。
    EnableWindow(window, FALSE);
    Report report(library);
    report.Load(selectedFile);
    if (fs::equivalent(selectedFile, salesTemplate)) {
        report.RegisterData(items);
        report.DesignWithPreviewData(); // 允许设计器按 F5 查看示例明细。
    } else {
        report.Design();
    }
}

/// <summary>重新读取磁盘文件，预览最近保存的内容。</summary>
void OnPreview(HWND window) {
    const auto& runtime = artsreport::Runtime::Current();
    if (runtime.Installed()) {
        runtime.ShowDialog(window, AR_PREVIEW, selectedFile, fs::equivalent(selectedFile, salesTemplate) ? items : nullptr);
        return;
    }
    EnableWindow(window, FALSE);
    Report report(library);
    report.Load(selectedFile);
    if (fs::equivalent(selectedFile, salesTemplate)) report.RegisterData(items);
    report.Show();
}

/// <summary>用系统窗口选择打印机，取消时返回空字符串。SDK 每次打印一份。</summary>
std::wstring SelectPrinter(HWND window) {
    PRINTDLGW picker{sizeof(picker)};
    picker.hwndOwner = window;
    picker.Flags = PD_PRINTSETUP;
    const bool accepted = PrintDlgW(&picker);
    const DWORD error = accepted ? 0 : CommDlgExtendedError();

    // DEVNAMES 按字符偏移保存队列名，释放系统对话框返回的句柄前先复制名称。
    std::wstring printer;
    if (accepted && picker.hDevNames) {
        if (auto names = static_cast<DEVNAMES*>(GlobalLock(picker.hDevNames))) {
            printer = reinterpret_cast<const wchar_t*>(names) + names->wDeviceOffset;
            GlobalUnlock(picker.hDevNames);
        }
    }
    GlobalFree(picker.hDevNames);
    GlobalFree(picker.hDevMode);
    if (error || (accepted && printer.empty()))
        throw std::runtime_error("无法获取所选打印机，未提交打印。");
    return printer;
}

/// <summary>只把报表送往用户本次选择的打印机。</summary>
void OnPrint(HWND window) {
    auto printer = SelectPrinter(window);
    if (printer.empty()) return;

    const auto& runtime = artsreport::Runtime::Current();
    if (runtime.Installed()) {
        runtime.Print(selectedFile, fs::equivalent(selectedFile, salesTemplate) ? items : nullptr, printer);
        SetDlgItemTextW(window, IDC_STATUS, L"已向所选打印机提交一份，请检查打印队列。");
        return;
    }
    Report report(library);
    report.Load(selectedFile);
    // 外部模板可能没有 Items 表，空字符串表示不向原生打印接口传入数据。
    report.RegisterData(fs::equivalent(selectedFile, salesTemplate) ? items : "");
    report.Print(printer);
    SetDlgItemTextW(window, IDC_STATUS, L"已调用所选打印机，请在系统队列中检查进度。");
}

/// <summary>直接调用系统默认打印机。此按钮不打开选机框。</summary>
void OnSilentPrint(HWND window) {
    const auto& runtime = artsreport::Runtime::Current();
    if (runtime.Installed()) {
        runtime.Print(selectedFile, fs::equivalent(selectedFile, salesTemplate) ? items : nullptr);
        SetDlgItemTextW(window, IDC_STATUS, L"已提交一份，请检查报表指定或默认打印机的队列。");
        return;
    }
    Report report(library);
    report.Load(selectedFile);
    report.RegisterData(fs::equivalent(selectedFile, salesTemplate) ? items : "");
    report.Print();
    SetDlgItemTextW(window, IDC_STATUS, L"已调用默认打印机，请在系统队列中检查进度。");
}

/// <summary>每个按钮对应一个事件。SDK 显示窗口期间禁止重复操作。</summary>
INT_PTR CALLBACK DialogProc(HWND window, UINT message, WPARAM wParam, LPARAM) {
    if (message == WM_INITDIALOG) {
        SetDlgItemTextW(window, IDC_FILE_PATH, selectedFile.c_str());
        if (verifyRuntime) {
            // 模态对话框首次空闲才会自动显示，先显示主窗再发起同步验收。
            ShowWindow(window, SW_SHOW);
            UpdateWindow(window);
            if (!PostMessageW(window, VerifyMessage, 0, 0)) EndDialog(window, 1);
        }
        return TRUE;
    }
    if (busy && (message == WM_COMMAND || message == WM_CLOSE)) return TRUE;
    if (message == VerifyMessage && verifyRuntime) {
        busy = true;
        const bool passed = VerifyRuntime(window, library.parent_path(), OnPreview, OnDesign);
        EndDialog(window, passed ? 0 : 1);
        return TRUE;
    }
    if (message != WM_COMMAND || HIWORD(wParam) != BN_CLICKED) return FALSE;
    SetDlgItemTextW(window, IDC_STATUS, L"");
    busy = true;
    try {
        switch (LOWORD(wParam)) {
        case IDCANCEL: EndDialog(window, 0); return TRUE;
        case IDC_SELECT_FILE: OnSelectFile(window); break;
        case IDC_DESIGN: OnDesign(window); break;
        case IDC_PREVIEW: OnPreview(window); break;
        case IDC_PRINT: OnPrint(window); break;
        case IDC_SILENT_PRINT: OnSilentPrint(window); break;
        default: busy = false; return FALSE;
        }
    } catch (const winrt::hresult_error& error) {
        SetDlgItemTextW(window, IDC_STATUS, error.message().c_str());
    } catch (const std::exception& error) {
        SetDlgItemTextW(window, IDC_STATUS, artsreport::Wide(error.what()).c_str());
    }
    busy = false;
    if (!IsWindowEnabled(window)) EnableWindow(window, TRUE);
    return TRUE;
}
}

/// <summary>从程序所在目录加载原生库和随附的销售清单模板。</summary>
int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR args, int) {
    verifyRuntime = std::wstring_view(args) == L"--verify-runtime";
    winrt::init_apartment(winrt::apartment_type::single_threaded);
    wchar_t exe[32768]{};
    GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
    auto directory = fs::path(exe).parent_path();
    library = directory / "ArtsReportPrint.dll";
    salesTemplate = directory / "hello.artsreport.json";
    selectedFile = salesTemplate;
    return DialogBoxW(instance, MAKEINTRESOURCEW(IDD_REPORT), nullptr, DialogProc) == 0 ? 0 : 1;
}

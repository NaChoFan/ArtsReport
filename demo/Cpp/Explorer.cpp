#include "Explorer.hpp"

#include <shellapi.h>
#include <stdexcept>
#include <string>

namespace fs = std::filesystem;
using demo::cpp::GetNativeExampleCatalog;
using demo::cpp::NativeExampleMetadata;

namespace {

constexpr int IDC_EXAMPLE_LIST = 301;
constexpr int IDC_RUN_BUTTON = 302;
constexpr int IDC_COPY_SOURCE_BUTTON = 303;
constexpr int IDC_OPEN_OUTPUT_BUTTON = 304;
constexpr int IDC_OVERVIEW_EDIT = 305;
constexpr int IDC_SOURCE_EDIT = 306;
constexpr int IDC_RESULT_EDIT = 307;
constexpr int IDR_EXAMPLES_SOURCE = 210;

/// <summary>
/// 将换行统一规范为 Windows EDIT 控件所需的 CRLF。
/// </summary>
std::wstring NormalizeCrLf(const std::wstring& input) {
    std::wstring output;
    output.reserve(input.size() + 32);
    for (size_t i = 0; i < input.size(); ++i) {
        if (input[i] == L'\n' && (i == 0 || input[i - 1] != L'\r')) {
            output.push_back(L'\r');
        }
        output.push_back(input[i]);
    }
    return output;
}

/// <summary>
/// 从嵌入资源读取当前编译版本 Examples.cpp 中指定示例函数的完整代码与中文注释。
/// </summary>
std::wstring ReadEmbeddedExampleSource(const std::string& key) {
    HMODULE module = GetModuleHandleW(nullptr);
    HRSRC resource = FindResourceW(module, MAKEINTRESOURCEW(IDR_EXAMPLES_SOURCE), RT_RCDATA);
    if (!resource) {
        throw std::runtime_error("嵌入的 Examples.cpp 源码资源缺失。");
    }

    HGLOBAL loaded = LoadResource(module, resource);
    const char* rawData = static_cast<const char*>(LockResource(loaded));
    DWORD rawSize = SizeofResource(module, resource);
    std::string source(rawData, rawSize);

    std::string marker = "// example:" + key;
    size_t start = source.find(marker);
    if (start == std::string::npos) {
        throw std::runtime_error("未在 Examples.cpp 中找到源码标记：" + key);
    }

    size_t bodyStart = source.find('\n', start);
    if (bodyStart == std::string::npos) {
        bodyStart = start;
    } else {
        ++bodyStart;
    }

    size_t end = source.find("// example:", bodyStart);
    std::string snippet = (end == std::string::npos)
        ? source.substr(bodyStart)
        : source.substr(bodyStart, end - bodyStart);

    return NormalizeCrLf(artsreport::Wide(snippet));
}

/// <summary>
/// 拼接当前示例的方法概览文案（分类、核心 API、用途、参数与预期效果）。
/// </summary>
std::wstring FormatOverviewText(const NativeExampleMetadata& item) {
    std::wstring text;
    text += L"【分类】" + item.category + L"  |  【示例】" + item.title + L"\r\n";
    text += L"【核心 API】" + item.apiSignature + L"\r\n";
    text += L"【干啥用的】" + item.purpose + L"\r\n";
    text += L"【参数说明】\r\n" + item.parameters + L"\r\n";
    text += L"【调用效果】" + item.expectedEffect;
    return text;
}

/// <summary>
/// 将指定 Unicode 文本写入 Windows 系统剪贴板。
/// </summary>
void CopyUnicodeToClipboard(HWND owner, const std::wstring& text) {
    if (!OpenClipboard(owner)) {
        return;
    }

    EmptyClipboard();
    size_t byteCount = (text.size() + 1) * sizeof(wchar_t);
    HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, byteCount);
    if (memory != nullptr) {
        void* dest = GlobalLock(memory);
        if (dest != nullptr) {
            memcpy(dest, text.c_str(), byteCount);
            GlobalUnlock(memory);
            SetClipboardData(CF_UNICODETEXT, memory);
        } else {
            GlobalFree(memory);
        }
    }
    CloseClipboard();
}

/// <summary>
/// 获取当前在左侧列表中选中的示例索引，未选中时返回 -1。
/// </summary>
int GetSelectedExampleIndex(HWND dialog) {
    LRESULT index = SendDlgItemMessageW(dialog, IDC_EXAMPLE_LIST, LB_GETCURSEL, 0, 0);
    if (index == LB_ERR) {
        return -1;
    }
    return static_cast<int>(index);
}

/// <summary>
/// 根据选中索引刷新右侧概览卡片与源码框（不自动触发执行副作用）。
/// </summary>
void DisplaySelectedExample(HWND dialog, int index) {
    const auto& catalog = GetNativeExampleCatalog();
    if (index < 0 || static_cast<size_t>(index) >= catalog.size()) {
        return;
    }

    const NativeExampleMetadata& item = catalog[static_cast<size_t>(index)];
    SetDlgItemTextW(dialog, IDC_OVERVIEW_EDIT, FormatOverviewText(item).c_str());
    SetDlgItemTextW(dialog, IDC_SOURCE_EDIT, ReadEmbeddedExampleSource(item.sourceKey).c_str());
    SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"已加载方法说明与源码。点击左下角“运行所选示例”体验实际调用效果。");
}

/// <summary>
/// 执行当前在左侧列表选中的 C++ 示例，并将结果反馈到状态框。
/// </summary>
void ExecuteSelectedExample(HWND dialog, const fs::path& directory) {
    int index = GetSelectedExampleIndex(dialog);
    const auto& catalog = GetNativeExampleCatalog();
    if (index < 0 || static_cast<size_t>(index) >= catalog.size()) {
        SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"请先在左侧列表选择一个 C++ 示例。");
        return;
    }

    const NativeExampleMetadata& item = catalog[static_cast<size_t>(index)];
    if (item.requiresPrintConfirmation) {
        int answer = MessageBoxW(
            dialog,
            L"确定向操作系统默认打印机提交一份示例报表吗？",
            L"确认打印",
            MB_OKCANCEL | MB_ICONQUESTION);
        if (answer != IDOK) {
            SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"已取消打印，未向默认打印队列提交任务。");
            return;
        }
    }

    EnableWindow(dialog, FALSE);
    SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"正在执行当前 C++ 示例…");
    try {
        std::wstring result = item.execute(directory);
        SetDlgItemTextW(dialog, IDC_RESULT_EDIT, result.c_str());
    } catch (const std::exception& error) {
        SetDlgItemTextW(dialog, IDC_RESULT_EDIT, (L"执行失败：" + artsreport::Wide(error.what())).c_str());
    } catch (...) {
        SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"执行失败：请检查 ArtsReportPrint.dll、模板及 DesktopHost 依赖。");
    }
    EnableWindow(dialog, TRUE);
}

INT_PTR CALLBACK ExplorerDialogProc(HWND dialog, UINT message, WPARAM wparam, LPARAM lparam) {
    switch (message) {
    case WM_INITDIALOG: {
        SetWindowLongPtrW(dialog, DWLP_USER, lparam);

        // 为源码框配置等宽字体 Consolas，提升代码阅读体验。
        HFONT monoFont = CreateFontW(
            -14, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
            CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");
        if (monoFont != nullptr) {
            SendDlgItemMessageW(dialog, IDC_SOURCE_EDIT, WM_SETFONT, reinterpret_cast<WPARAM>(monoFont), TRUE);
            SetPropW(dialog, L"ArtsReportMonoFont", monoFont);
        }

        const auto& catalog = GetNativeExampleCatalog();
        for (const auto& item : catalog) {
            std::wstring label = L"[" + item.category + L"] " + item.title;
            SendDlgItemMessageW(dialog, IDC_EXAMPLE_LIST, LB_ADDSTRING, 0, reinterpret_cast<LPARAM>(label.c_str()));
        }

        SendDlgItemMessageW(dialog, IDC_EXAMPLE_LIST, LB_SETCURSEL, 0, 0);
        DisplaySelectedExample(dialog, 0);
        return TRUE;
    }

    case WM_CLOSE:
        EndDialog(dialog, 0);
        return TRUE;

    case WM_DESTROY: {
        if (auto font = reinterpret_cast<HFONT>(RemovePropW(dialog, L"ArtsReportMonoFont"))) {
            DeleteObject(font);
        }
        return TRUE;
    }

    case WM_COMMAND: {
        int controlId = LOWORD(wparam);
        int notifyCode = HIWORD(wparam);

        if (controlId == IDCANCEL) {
            EndDialog(dialog, 0);
            return TRUE;
        }

        if (controlId == IDC_EXAMPLE_LIST && notifyCode == LBN_SELCHANGE) {
            DisplaySelectedExample(dialog, GetSelectedExampleIndex(dialog));
            return TRUE;
        }

        if (notifyCode != BN_CLICKED) {
            return FALSE;
        }

        const auto& directory = *reinterpret_cast<const fs::path*>(GetWindowLongPtrW(dialog, DWLP_USER));

        if (controlId == IDC_RUN_BUTTON) {
            ExecuteSelectedExample(dialog, directory);
            return TRUE;
        }

        if (controlId == IDC_COPY_SOURCE_BUTTON) {
            int length = GetWindowTextLengthW(GetDlgItem(dialog, IDC_SOURCE_EDIT));
            if (length > 0) {
                std::wstring buffer(static_cast<size_t>(length) + 1, L'\0');
                GetDlgItemTextW(dialog, IDC_SOURCE_EDIT, buffer.data(), length + 1);
                buffer.resize(static_cast<size_t>(length));
                CopyUnicodeToClipboard(dialog, buffer);
                SetDlgItemTextW(dialog, IDC_RESULT_EDIT, L"已将当前 C++ 示例源码复制到剪贴板。");
            }
            return TRUE;
        }

        if (controlId == IDC_OPEN_OUTPUT_BUTTON) {
            fs::path outputDir = directory / "ReportTemp";
            fs::create_directories(outputDir);
            ShellExecuteW(dialog, L"open", outputDir.wstring().c_str(), nullptr, nullptr, SW_SHOWNORMAL);
            return TRUE;
        }

        return FALSE;
    }

    default:
        return FALSE;
    }
}

} // namespace

void ShowExampleExplorer(const fs::path& directory) {
    INT_PTR result = DialogBoxParamW(
        GetModuleHandleW(nullptr),
        MAKEINTRESOURCEW(200),
        nullptr,
        ExplorerDialogProc,
        reinterpret_cast<LPARAM>(&directory));

    if (result == -1) {
        throw std::runtime_error("创建 C++ 交互式示例窗口失败。");
    }
}

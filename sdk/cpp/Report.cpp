#include "Report.hpp"
#include <fstream>
#include <iterator>
#include <mutex>
#include <stdexcept>
#include <vector>
#include <objbase.h>

namespace fs = std::filesystem;
namespace artsreport {
std::string Utf8(const std::wstring& value) {
    if (value.empty()) return {};
    int size = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    if (!size) throw std::runtime_error("UTF-16 转换失败");
    std::string result(size, '\0');
    WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), result.data(), size, nullptr, nullptr);
    return result;
}
std::wstring Wide(const std::string& value) {
    if (value.empty()) return {};
    int size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), nullptr, 0);
    if (!size) throw std::runtime_error("UTF-8 转换失败");
    std::wstring result(size, L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, value.data(), static_cast<int>(value.size()), result.data(), size);
    return result;
}
std::string ReadUtf8(const fs::path& path) {
    std::ifstream input(path, std::ios::binary);
    if (!input) throw std::runtime_error("文件读取失败：" + Utf8(path.wstring()));
    std::string text{std::istreambuf_iterator<char>(input), {}};
    if (text.starts_with("\xef\xbb\xbf")) text.erase(0, 3);
    return text;
}
static std::string JsonString(const std::string& value) {
    const char* hex = "0123456789abcdef";
    std::string result = "\"";
    for (unsigned char c : value) {
        if (c == '"' || c == '\\') { result += '\\'; result += static_cast<char>(c); }
        else if (c < 32) { result += "\\u00"; result += hex[c >> 4]; result += hex[c & 15]; }
        else result += static_cast<char>(c);
    }
    return result + "\"";
}
// Native AOT 不支持卸载。每个绝对路径只装载一次，多个 Report 实例可以共用相同模块。
static HMODULE LoadPrintingModule(const fs::path& library) {
    static std::mutex gate;
    static std::map<fs::path, HMODULE> modules;
    const auto path = fs::absolute(library).lexically_normal();
    std::lock_guard guard(gate);
    auto& module = modules[path];
    if (!module) module = LoadLibraryExW(path.c_str(), nullptr,
        LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    return module;
}
Report::Report(const fs::path& library) {
    library_ = LoadPrintingModule(library);
    if (!library_) throw std::runtime_error("无法加载 ArtsReportPrint.dll 及其同目录依赖");
    // 旧版 DLL 仍可提供导出和窗口服务，只有直接打印时才要求新版报表打印入口。
    exportPdf_ = reinterpret_cast<RenderFunction>(GetProcAddress(library_, "fa_export_pdf"));
    exportHtml_ = reinterpret_cast<RenderFunction>(GetProcAddress(library_, "fa_render_preview_html"));
    printReport_ = reinterpret_cast<RenderFunction>(GetProcAddress(library_, "fa_print_report"));
    error_ = reinterpret_cast<BufferFunction>(GetProcAddress(library_, "fa_last_error"));
    printers_ = reinterpret_cast<BufferFunction>(GetProcAddress(library_, "fa_get_printers"));
    if (!exportPdf_ || !exportHtml_ || !error_ || !printers_) { throw std::runtime_error("Native ABI 入口缺失"); }
    GUID id{};
    if (FAILED(CoCreateGuid(&id))) { throw std::runtime_error("创建会话标识失败"); }
    wchar_t guid[40]{}; StringFromGUID2(id, guid, 40);
    temporary_ = fs::temp_directory_path() / "ArtsReportCpp" / guid;
    designer_ = fs::absolute(library).parent_path() / "DesktopHost" / "ArtsReport.DesktopHost.exe";
}
Report::~Report() {
    // 仅清理本次会话的临时目录，析构期间不抛出文件系统异常。
    std::error_code ignored; fs::remove_all(temporary_, ignored);
}
void Report::Check(int code) const {
    if (code == 0) return;
    std::vector<char> error(65536);
    int result = error_(error.data(), static_cast<int>(error.size()));
    throw std::runtime_error(result == 0 ? error.data() : "Native 操作失败，错误详情读取失败");
}
void Report::Load(const fs::path& path) {
    std::string content = ReadUtf8(path);
    content_ = std::move(content); fileName_ = Utf8(path.filename().wstring());sourcePath_=fs::absolute(path);
}
void Report::RegisterData(std::string json) { data_ = std::move(json); }
void Report::SetParameter(std::string name, std::string value) { parameters_[std::move(name)] = std::move(value); }
std::string Report::Options() const {
    if (content_.empty()) throw std::runtime_error("请先加载模板");
    std::string json = "{\"templateFileName\":" + JsonString(fileName_) + ",\"dataSourceName\":\"Items\",\"parameters\":{";
    bool first = true;
    for (const auto& [name, value] : parameters_) { if (!first) json += ','; first = false; json += JsonString(name) + ':' + JsonString(value); }
    return json + "}}";
}
// 模板正文、业务 JSON、输出路径和选项均以 UTF-8 传给 DLL；返回码交给 Check 处理。
void Report::ExportPdf(const fs::path& path) const { auto options = Options(); auto output = Utf8(fs::absolute(path).wstring()); Check(exportPdf_(content_.c_str(), data_.c_str(), output.c_str(), options.c_str())); }
void Report::ExportHtml(const fs::path& path) const { auto options = Options(); auto output = Utf8(fs::absolute(path).wstring()); Check(exportHtml_(content_.c_str(), data_.c_str(), output.c_str(), options.c_str())); }
void Report::SaveTemplate(const fs::path& path) const {
    if(content_.empty())throw std::runtime_error("请先加载有效模板");
    auto extension = path.extension().wstring(), expected = fs::path(Wide(fileName_)).extension().wstring();
    if (_wcsicmp(extension.c_str(), expected.c_str()) != 0) throw std::runtime_error("保存副本必须保留当前模板格式扩展名");
    std::ofstream output(path, std::ios::binary); output << content_; if (!output) throw std::runtime_error("模板保存失败");
}
std::string Report::Printers() const {
    std::vector<char> buffer(65536);
    int code = printers_(buffer.data(), static_cast<int>(buffer.size()));
    while (code == 3 && buffer.size() < 16 * 1024 * 1024) { buffer.resize(buffer.size() * 2); code = printers_(buffer.data(), static_cast<int>(buffer.size())); }
    Check(code); return buffer.data();
}
void Report::Print(const std::wstring& printer) const {
    if (!printReport_) throw std::runtime_error("缺少 fa_print_report，请升级 ArtsReportPrint 动态库后再打印");
    auto options = Options();
    auto name = Utf8(printer);
    Check(printReport_(content_.c_str(), data_.c_str(), name.empty() ? nullptr : name.c_str(), options.c_str()));
}
}

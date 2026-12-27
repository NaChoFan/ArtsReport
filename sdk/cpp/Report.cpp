#include "Report.hpp"
#include <fstream>
#include <iterator>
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
Report::Report(const fs::path& library) {
    // 绝对路径限定要加载的 DLL；标志让系统从 DLL 同目录解析本机依赖。
    library_ = LoadLibraryExW(fs::absolute(library).c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!library_) throw std::runtime_error("无法加载 ArtsReportPrint.dll 及其同目录依赖");
    // 按 C ABI 导出名获取函数地址；缺少任一入口时拒绝继续调用。
    exportPdf_ = reinterpret_cast<RenderFunction>(GetProcAddress(library_, "fa_export_pdf"));
    exportHtml_ = reinterpret_cast<RenderFunction>(GetProcAddress(library_, "fa_render_preview_html"));
    print_ = reinterpret_cast<PrintFunction>(GetProcAddress(library_, "fa_print_pdf"));
    error_ = reinterpret_cast<BufferFunction>(GetProcAddress(library_, "fa_last_error"));
    printers_ = reinterpret_cast<BufferFunction>(GetProcAddress(library_, "fa_get_printers"));
    if (!exportPdf_ || !exportHtml_ || !print_ || !error_ || !printers_) { FreeLibrary(library_); library_ = nullptr; throw std::runtime_error("Native ABI 入口缺失"); }
    GUID id{};
    if (FAILED(CoCreateGuid(&id))) { FreeLibrary(library_); library_ = nullptr; throw std::runtime_error("创建会话标识失败"); }
    wchar_t guid[40]{}; StringFromGUID2(id, guid, 40);
    temporary_ = fs::temp_directory_path() / "ArtsReportCpp" / guid;
    designer_ = fs::absolute(library).parent_path() / "DesktopHost" / "ArtsReport.DesktopHost.exe";
}
Report::~Report() {
    // Shell 打印可能仍使用临时 PDF，清理失败时留给系统临时目录管理。
    std::error_code ignored; fs::remove_all(temporary_, ignored);
    if (library_) FreeLibrary(library_);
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
    fs::create_directories(temporary_);
    // 每次保留独立文件，避免覆盖尚被系统阅读器异步读取的打印内容。
    GUID id{}; if (FAILED(CoCreateGuid(&id))) throw std::runtime_error("创建打印标识失败");
    wchar_t guid[40]{}; StringFromGUID2(id, guid, 40);
    fs::path pdf = temporary_ / (std::wstring(guid) + L".pdf"); ExportPdf(pdf);
    auto path = Utf8(pdf.wstring()); auto name = Utf8(printer);
    Check(print_(path.c_str(), name.empty() ? nullptr : name.c_str(), "{\"copies\":1}"));
}
}

#pragma once
#include <windows.h>
#include <filesystem>
#include <map>
#include <string>

namespace artsreport {
// UTF-8 是 C ABI 边界的统一编码，文件路径在进入 Win32 前转换为 UTF-16。
std::string Utf8(const std::wstring& value);
std::wstring Wide(const std::string& value);
std::string ReadUtf8(const std::filesystem::path& path);

// C++ RAII 门面：渲染/打印直连 Native DLL，Show/Design 使用正式产品自带窗口。
class Report final {
public:
    // library 是本机 DLL 的绝对路径，依赖库必须与其匹配。
    explicit Report(const std::filesystem::path& library);
    ~Report();
    Report(const Report&) = delete;
    Report& operator=(const Report&) = delete;
    // path 指向模板文件；读取正文并保留扩展名供 DLL 识别格式。
    void Load(const std::filesystem::path& path);
    // json 是 Items 的 UTF-8 业务数组正文，不是文件路径。
    void RegisterData(std::string json);
    // name 必须对应模板参数名，value 是业务方提供的 UTF-8 值。
    void SetParameter(std::string name, std::string value);
    // path 是输出 PDF 文件路径，模板和数据一起传入动态库。
    void ExportPdf(const std::filesystem::path& path) const;
    // path 是输出 HTML 路径，调用与 PDF 相同的模板和绑定。
    void ExportHtml(const std::filesystem::path& path) const;
    // path 是模板副本路径，扩展名必须与当前模板一致。
    void SaveTemplate(const std::filesystem::path& path) const;
    // 按模板布局直接打印。printer 为空时先取模板默认队列，再取系统默认队列。
    void Print(const std::wstring& printer = L"") const;
    // 打开产品设计窗口；只有收到产品保存回执才更新模板。
    void Design();
    /// <summary>允许本次设计器 F5 使用已登记的 Items 样本。运行参数不随样本传入，保存时不写入样本。</summary>
    void DesignWithPreviewData();
    // 打开产品自带预览窗口，调用方不绘制窗体。
    void Show();
    // 后台验证真实产品窗口协议和数据渲染，不显示窗口或查询设备。
    void VerifyWindowProtocol();
    // 返回 DLL 查询的打印机 JSON，不保证设备在线。
    std::string Printers() const;
    const std::filesystem::path& TemporaryDirectory() const { return temporary_; }
    // 返回加载或设计保存的模板绝对路径；新模板尚未保存时为空。
    std::wstring TemplatePath() const { return sourcePath_.wstring(); }
    std::wstring TemplateFileName() const { return Wide(fileName_); }
private:
#ifdef ARTSREPORT_TESTING
    friend struct ProductWindowTestAccess;
#endif
    using RenderFunction = int(__cdecl*)(const char*, const char*, const char*, const char*);
    using BufferFunction = int(__cdecl*)(char*, int);
    HMODULE library_{};
    RenderFunction exportPdf_{};
    RenderFunction exportHtml_{};
    RenderFunction printReport_{};
    BufferFunction error_{};
    BufferFunction printers_{};
    std::filesystem::path temporary_;
    std::filesystem::path designer_;
    std::filesystem::path sourcePath_;
    std::string content_;
    std::string fileName_;
    std::string data_ = "[]";
    std::map<std::string, std::string> parameters_;
    std::string Options() const;
    void Check(int code) const;
    std::string CallWindow(const wchar_t* mode, bool useDataForDesigner = false) const;
    void DesignCore(bool useDataForDesigner);
};
}

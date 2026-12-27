#include "Explorer.hpp"
#include "Report.hpp"

#include <fstream>
#include <stdexcept>
#include <string>
#include <vector>
#include <winrt/Windows.Data.Pdf.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Storage.h>

namespace fs = std::filesystem;
using artsreport::Report;
using namespace winrt::Windows::Data::Pdf;
using namespace winrt::Windows::Storage;
using namespace winrt::Windows::Storage::Streams;

namespace {

std::wstring FormatCurrentException() {
    try {
        throw;
    } catch (const winrt::hresult_error& error) {
        return std::wstring(error.message());
    } catch (const std::exception& error) {
        return artsreport::Wide(error.what());
    } catch (...) {
        return L"未知异常";
    }
}

/// <summary>
/// 使用 Windows 原生 WinRT PDF 栅格化接口将验证 PDF 的指定页转为 PNG 字节，校验生成物可正常渲染。
/// </summary>
std::vector<uint8_t> RasterizePdfPageToPng(const PdfDocument& pdf, uint32_t pageIndex) {
    auto page = pdf.GetPage(pageIndex);
    InMemoryRandomAccessStream stream;
    PdfPageRenderOptions options;
    options.DestinationWidth(1400);

    page.RenderToStreamAsync(stream, options).get();
    stream.Seek(0);
    if (stream.Size() > 64 * 1024 * 1024) {
        throw std::runtime_error("预览图片超过大小上限。");
    }

    DataReader reader(stream.GetInputStreamAt(0));
    auto size = static_cast<uint32_t>(stream.Size());
    reader.LoadAsync(size).get();

    std::vector<uint8_t> bytes(size);
    reader.ReadBytes(bytes);
    page.Close();
    return bytes;
}

/// <summary>
/// 校验 JSON / XML / FRX 三种模板格式通过 C++ Native ABI 渲染 HTML 与 PDF 并可被系统 PDF 栅格化。
/// </summary>
void RunThreeFormatAbiVerification(const fs::path& executableDir, Report& report) {
    fs::path outputDir = executableDir / "verification";
    fs::create_directories(outputDir);

    for (const wchar_t* templateName : { L"sales.artsreport.json", L"sales.artsreport.xml", L"sales.frx" }) {
        report.Load(executableDir / "templates" / templateName);
        fs::path htmlPath = outputDir / (std::wstring(templateName) + L".html");
        fs::path pdfPath = outputDir / (std::wstring(templateName) + L".pdf");

        report.ExportHtml(htmlPath);
        report.ExportPdf(pdfPath);

        std::string htmlText = artsreport::ReadUtf8(htmlPath);
        for (const char* expected : { "C++验收客户", "C++示例商品", "37.5" }) {
            if (htmlText.find(expected) == std::string::npos) {
                throw std::runtime_error(std::string("C++ ABI HTML 输出缺少预期文本：") + expected);
            }
        }

        StorageFile file = StorageFile::GetFileFromPathAsync(pdfPath.wstring()).get();
        PdfDocument document = PdfDocument::LoadFromFileAsync(file).get();
        std::vector<uint8_t> png = RasterizePdfPageToPng(document, 0);
        if (png.size() < 8 || png[0] != 137 || png[1] != 80) {
            throw std::runtime_error("Windows 原生 PDF 栅格化结果不是有效 PNG。");
        }

        std::ofstream image(outputDir / (std::wstring(templateName) + L".png"), std::ios::binary);
        image.write(reinterpret_cast<const char*>(png.data()), static_cast<std::streamsize>(png.size()));
    }

    std::ofstream(outputDir / "passed.txt")
        << "C++ Native ABI: JSON/XML/FRX + inline data + parameters + HTML/PDF + Windows native PDF raster passed. No print submitted.";
}

} // namespace

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    winrt::init_apartment(winrt::apartment_type::multi_threaded);

    fs::path executableDir;
    std::wstring commandLine = GetCommandLineW();

    try {
        wchar_t modulePath[32768]{};
        GetModuleFileNameW(nullptr, modulePath, 32768);
        executableDir = fs::path(modulePath).parent_path();

        if (commandLine.find(L"--verify-examples") != std::wstring::npos) {
            demo::cpp::VerifyNativeExamples(executableDir);
            return 0;
        }

        if (commandLine.find(L"--verify-ui-protocol") != std::wstring::npos) {
            Report report(executableDir / "ArtsReportPrint.dll");
            report.RegisterData(R"([{"Name":"C++示例商品","Quantity":3,"Price":12.5,"Amount":37.5}])");
            report.SetParameter("Caption", "C++验收客户 · 销售发货单");
            report.Load(executableDir / "templates" / "sales.artsreport.json");
            report.VerifyWindowProtocol();
            std::ofstream(executableDir / "ui-protocol-passed.txt")
                << "PASS: actual product DesktopHost pipe protocol + template/data/parameters + HTML/PDF/PNG. No UI or print.";
            return 0;
        }

        if (commandLine.find(L"--verify") != std::wstring::npos) {
            Report report(executableDir / "ArtsReportPrint.dll");
            report.RegisterData(R"([{"Name":"C++示例商品","Quantity":3,"Price":12.5,"Amount":37.5}])");
            report.SetParameter("Caption", "C++验收客户 · 销售发货单");
            RunThreeFormatAbiVerification(executableDir, report);
            return 0;
        }

        ShowExampleExplorer(executableDir);
        return 0;
    } catch (...) {
        std::wstring error = FormatCurrentException();
        OutputDebugStringW(error.c_str());

        if (commandLine.find(L"--verify") != std::wstring::npos) {
            std::ofstream file(executableDir / "verify-error.txt");
            file << artsreport::Utf8(error);
        } else {
            MessageBoxW(nullptr, error.c_str(), L"ArtsReport C++ Demo 启动失败", MB_OK | MB_ICONERROR);
        }
        return 1;
    }
}

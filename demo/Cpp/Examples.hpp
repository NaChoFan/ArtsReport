#pragma once

#include "Report.hpp"
#include <filesystem>
#include <string>
#include <vector>

namespace demo::cpp {

/// <summary>
/// 描述单个 C++ 原生 SDK 示例的完整开发者信息：用途、核心签名、参数说明、预期效果与执行函数。
/// </summary>
struct NativeExampleMetadata final {
    std::wstring category;
    std::wstring title;
    std::wstring apiSignature;
    std::wstring purpose;
    std::wstring parameters;
    std::wstring expectedEffect;
    std::string sourceKey;
    bool requiresPrintConfirmation = false;
    std::wstring (*execute)(const std::filesystem::path& directory) = nullptr;
};

// 以下公开示例函数均为可独立复制的 C++ SDK 接入代码，直接调用 ArtsReportPrint.dll 与配套 DesktopHost。

std::wstring RunPreviewReportExample(const std::filesystem::path& directory);
std::wstring RunExportPdfExample(const std::filesystem::path& directory);
std::wstring RunDesignBlankTemplateExample(const std::filesystem::path& directory);
std::wstring RunEditExistingTemplateExample(const std::filesystem::path& directory);
std::wstring RunLoadTemplateExample(const std::filesystem::path& directory);
std::wstring RunSaveTemplateCopyExample(const std::filesystem::path& directory);
std::wstring RunBindJsonDataExample(const std::filesystem::path& directory);
std::wstring RunSetParameterExample(const std::filesystem::path& directory);
std::wstring RunListPrintersExample(const std::filesystem::path& directory);
std::wstring RunPrintDefaultQueueExample(const std::filesystem::path& directory);

/// <summary>
/// 获取按学习顺序排列的全部 C++ 示例元数据清单。
/// </summary>
const std::vector<NativeExampleMetadata>& GetNativeExampleCatalog();

/// <summary>
/// 后台无界面校验模式（--verify-examples）：依次执行 5 个无窗口、无打印设备的独立示例。
/// </summary>
void VerifyNativeExamples(const std::filesystem::path& directory);

} // namespace demo::cpp

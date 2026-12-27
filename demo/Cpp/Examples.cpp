#include "Examples.hpp"

#include <commdlg.h>
#include <objbase.h>
#include <stdexcept>

namespace fs = std::filesystem;
using artsreport::Report;

namespace demo::cpp {

namespace {

/// <summary>
/// 生成用于本次独立输出文件的唯一标识字符串，防止误覆盖已有模板或 PDF。
/// </summary>
std::wstring CreateUniqueFileStem() {
    GUID id{};
    if (FAILED(CoCreateGuid(&id))) {
        throw std::runtime_error("创建唯一文件标识失败。");
    }

    wchar_t buffer[40]{};
    StringFromGUID2(id, buffer, 40);
    return std::wstring(buffer);
}

} // namespace

// example:Preview
/// <summary>
/// 用途：加载销售发货单模板、绑定 JSON 明细并打开产品自带的原生分页预览窗口。
/// 参数：directory 为包含 ArtsReportPrint.dll、templates/ 与 DesktopHost/ 的程序目录。
/// 效果：通过受控管道拉起产品 DesktopHost 原生分页预览窗，窗口关闭后返回结果提示。
/// </summary>
std::wstring RunPreviewReportExample(const fs::path& directory) {
    // 第 1 步：构造 RAII 报表门面，传入本机 C ABI 动态库路径。
    Report report(directory / "ArtsReportPrint.dll");

    // 第 2 步：加载模板并绑定 UTF-8 JSON 明细数组（注意：RegisterData 接收 JSON 正文，而非文件路径）。
    report.Load(directory / "templates" / "sales.artsreport.json");
    report.SetParameter("Caption", "C++ 原生分页预览示例");
    report.RegisterData(R"([
        {"Name":"精装笔记本","Quantity":2,"Price":15,"Amount":30},
        {"Name":"中性签字笔","Quantity":3,"Price":4,"Amount":12}
    ])");

    // 第 3 步：调用产品自带的原生预览窗（调用方无需自行绘制预览 UI）。
    report.Show();
    return L"原生分页预览窗口已关闭。";
}

// example:Pdf
/// <summary>
/// 用途：直接调用本机 C ABI 动态库将模板与业务 JSON 渲染为 PDF 文件并保存到 ReportTemp。
/// 参数：directory 为程序运行目录。
/// 效果：在 ReportTemp 目录生成新的 .pdf 文件，并返回完整文件路径。
/// </summary>
std::wstring RunExportPdfExample(const fs::path& directory) {
    // 第 1 步：创建 Report 并加载销售单模板。
    Report report(directory / "ArtsReportPrint.dll");
    report.Load(directory / "templates" / "sales.artsreport.json");

    // 第 2 步：设置标题参数并注册业务明细 JSON。
    report.SetParameter("Caption", "C++ 原生导出 PDF 示例");
    report.RegisterData(R"([{"Name":"C++ PDF 示例商品","Quantity":1,"Price":100,"Amount":100}])");

    // 第 3 步：准备唯一输出路径并导出 PDF（全程直连 Native DLL，无需启动浏览器或 WebView）。
    fs::path outputDir = directory / "ReportTemp";
    fs::create_directories(outputDir);
    fs::path pdfPath = outputDir / (CreateUniqueFileStem() + L".pdf");

    report.ExportPdf(pdfPath);
    return L"PDF 导出成功：" + pdfPath.wstring() + L"（" + std::to_wstring(fs::file_size(pdfPath)) + L" 字节）";
}

// example:Design
/// <summary>
/// 用途：直接打开产品自带的唯一 WASM 报表设计器新建空白模板。
/// 参数：directory 为程序运行目录（需同级部署 DesktopHost/ 目录）。
/// 效果：弹出可视化设计器；点击保存时原子写入 ReportTemp，并通过 TemplatePath() 返回最终路径。
/// </summary>
std::wstring RunDesignBlankTemplateExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");

    // 无需先调用 Load()：产品会自动初始化标准空白模板草稿；仅在收到完整保存回执后才更新 TemplatePath()。
    report.Design();

    return report.TemplatePath().empty()
        ? L"设计器已关闭（未保存模板）。"
        : L"新模板已保存：" + report.TemplatePath();
}

// example:Edit
/// <summary>
/// 用途：通过系统文件框选择本地 JSON/XML/FRX 模板并在设计器中编辑，保存时自动按原格式回写原路径。
/// 参数：directory 为程序运行目录。
/// 效果：先选择文件，再打开产品设计器编辑；关闭后返回实际模板文件路径。
/// </summary>
std::wstring RunEditExistingTemplateExample(const fs::path& directory) {
    wchar_t selectedPath[32768]{};
    OPENFILENAMEW dialog{};
    dialog.lStructSize = sizeof(dialog);
    dialog.lpstrFile = selectedPath;
    dialog.nMaxFile = 32768;
    dialog.lpstrFilter = L"报表模板 (*.json;*.xml;*.frx)\0*.json;*.xml;*.frx\0\0";
    dialog.Flags = OFN_FILEMUSTEXIST | OFN_NOCHANGEDIR;

    if (!GetOpenFileNameW(&dialog)) {
        return L"已取消选择模板文件。";
    }

    Report report(directory / "ArtsReportPrint.dll");

    // Load() 记录原始路径与扩展名格式；Design() 内点击“保存”会原子覆盖原文件。
    report.Load(selectedPath);
    report.Design();
    return L"模板文件路径：" + report.TemplatePath();
}

// example:Load
/// <summary>
/// 用途：验证 C++ SDK 加载本地模板文件，并按扩展名识别模板格式（JSON/XML/FRX）。
/// 参数：directory 为程序运行目录。
/// 效果：加载 templates/sales.artsreport.json 并返回已记录的模板文件名。
/// </summary>
std::wstring RunLoadTemplateExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");

    // Load 读取 UTF-8 模板正文并记住扩展名，供后续导出/保存自动匹配序列化器。
    report.Load(directory / "templates" / "sales.artsreport.json");
    return L"模板加载成功：" + report.TemplateFileName();
}

// example:Save
/// <summary>
/// 用途：将当前加载的模板另存为独立副本到 ReportTemp 目录，避免修改原始示例模板。
/// 参数：directory 为程序运行目录。
/// 效果：生成新的 .artsreport.json 副本文件并返回路径。
/// </summary>
std::wstring RunSaveTemplateCopyExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");
    report.Load(directory / "templates" / "sales.artsreport.json");

    fs::path outputDir = directory / "ReportTemp";
    fs::create_directories(outputDir);
    fs::path copyPath = outputDir / (CreateUniqueFileStem() + L".artsreport.json");

    // 目标扩展名应与原模板保持一致；每次使用唯一文件名防止误覆盖。
    report.SaveTemplate(copyPath);
    return L"模板副本已保存：" + copyPath.wstring();
}

// example:Data
/// <summary>
/// 用途：将 UTF-8 JSON 明细数组绑定到模板数据源 Items 并导出静态 HTML 核对结果。
/// 参数：directory 为程序运行目录。
/// 效果：在临时目录生成 data.html 并返回输出文件路径与字节大小。
/// </summary>
std::wstring RunBindJsonDataExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");
    report.Load(directory / "templates" / "sales.artsreport.json");

    // RegisterData 传入业务数组 JSON 字符串，其中字段 Name/Quantity/Price/Amount 需与模板一致。
    report.RegisterData(R"([{"Name":"C++ 数据绑定商品","Quantity":2,"Price":100,"Amount":200}])");

    fs::create_directories(report.TemporaryDirectory());
    fs::path htmlPath = report.TemporaryDirectory() / "data.html";
    report.ExportHtml(htmlPath);

    return L"JSON 数据绑定并渲染 HTML 成功：" + htmlPath.wstring() + L"（"
        + std::to_wstring(fs::file_size(htmlPath)) + L" 字节）";
}

// example:Parameter
/// <summary>
/// 用途：通过 SetParameter 向模板参数 Parameters.Caption 注入运行时标题（不修改模板文件）。
/// 参数：directory 为程序运行目录。
/// 效果：生成 parameter.html 并返回文件路径与字节大小。
/// </summary>
std::wstring RunSetParameterExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");
    report.Load(directory / "templates" / "sales.artsreport.json");

    // 第一个参数为模板参数名（Caption），第二个参数为 UTF-8 值。
    // 注：Native AOT 动态库不执行 Roslyn 动态编译，业务值建议在 C++ 宿主算好后通过参数传入。
    report.SetParameter("Caption", "由 C++ 演示台传入的动态标题");

    fs::create_directories(report.TemporaryDirectory());
    fs::path htmlPath = report.TemporaryDirectory() / "parameter.html";
    report.ExportHtml(htmlPath);

    return L"标题参数注入并渲染 HTML 成功：" + htmlPath.wstring() + L"（"
        + std::to_wstring(fs::file_size(htmlPath)) + L" 字节）";
}

// example:Printers
/// <summary>
/// 用途：调用 C ABI 接口枚举当前操作系统登记的打印队列（返回 JSON 数组）。
/// 参数：directory 为程序运行目录。
/// 效果：无需加载模板，直接返回本机打印队列 JSON 文本（发现队列不代表物理设备在线）。
/// </summary>
std::wstring RunListPrintersExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");
    return L"系统打印队列（JSON）：\r\n" + artsreport::Wide(report.Printers());
}

// example:Print
/// <summary>
/// 用途：在用户二次确认后，调用 Native DLL 向操作系统默认打印机提交一份示例报表。
/// 参数：directory 为程序运行目录。
/// 效果：向默认打印队列提交打印任务（返回成功仅表示系统已受理作业，不代表纸张已出纸）。
/// </summary>
std::wstring RunPrintDefaultQueueExample(const fs::path& directory) {
    Report report(directory / "ArtsReportPrint.dll");
    report.Load(directory / "templates" / "sales.artsreport.json");
    report.RegisterData(R"([{"Name":"C++ 打印示例商品","Quantity":1,"Price":100,"Amount":100}])");

    // 不传打印机名称（空字符串）表示使用操作系统默认打印队列。
    report.Print();
    return L"已向系统默认打印队列提交作业（返回成功仅表示已受理）。";
}
// example:End

const std::vector<NativeExampleMetadata>& GetNativeExampleCatalog() {
    static const std::vector<NativeExampleMetadata> catalog = {
        {
            L"桌面窗口",
            L"预览示例报表（原生分页窗口）",
            L"report.Load(path); report.RegisterData(json); report.Show();",
            L"加载销售发货单模板并绑定 JSON 明细，通过配套产品 DesktopHost 打开原生分页预览窗口。",
            L"1. library：ArtsReportPrint.dll 路径\r\n2. path：模板绝对路径\r\n3. json：Items 数据源 UTF-8 JSON 数组正文（非文件路径）",
            L"弹出可缩放、翻页的原生预览窗体；调用方无需自己绘制窗口或启动 Web 服务。",
            "Preview",
            false,
            &RunPreviewReportExample
        },
        {
            L"导出文件",
            L"导出示例 PDF（直连 Native DLL）",
            L"report.ExportPdf(outputPath);",
            L"不经过桌面窗口或浏览器，直接由 Native AOT 动态库将模板与业务 JSON 渲染为 PDF 文件。",
            L"1. path：模板绝对路径\r\n2. json：Items UTF-8 JSON 正文\r\n3. outputPath：目标 PDF 绝对路径",
            L"在程序目录 ReportTemp 下生成唯一命名的 .pdf 文件并反馈字节大小。",
            "Pdf",
            false,
            &RunExportPdfExample
        },
        {
            L"模板设计",
            L"新建空白模板（WASM 设计器）",
            L"report.Design();",
            L"无需提前创建模板文件，直接通过产品 DesktopHost 打开唯一一套 WASM 可视化报表设计器。",
            L"无须预加载模板；仅需同级部署 DesktopHost/ 目录及本机 WebView2 Runtime。",
            L"弹出设计器；点击保存时原子写入 ReportTemp，并通过 report.TemplatePath() 返回保存路径。",
            "Design",
            false,
            &RunDesignBlankTemplateExample
        },
        {
            L"模板设计",
            L"编辑已有模板（保存回写原路径）",
            L"report.Load(existingPath); report.Design();",
            L"弹出系统文件选择框读取本地 JSON/XML/FRX 模板并在设计器中继续编辑。",
            L"existingPath：本地已有模板绝对路径（扩展名决定回写格式）。",
            L"在设计器中点击“保存”会原子覆盖原文件并保持原有模板格式。",
            "Edit",
            false,
            &RunEditExistingTemplateExample
        },
        {
            L"模板管理",
            L"读取模板文件（识别格式）",
            L"report.Load(templatePath);",
            L"从磁盘读取模板内容并按扩展名自动登记 JSON / XML / FRX 序列化格式。",
            L"templatePath：本地模板绝对路径（示例使用 templates/sales.artsreport.json）。",
            L"成功加载到内存并在结果区返回已登记的模板文件名。",
            "Load",
            false,
            &RunLoadTemplateExample
        },
        {
            L"模板管理",
            L"另存模板副本到 ReportTemp",
            L"report.SaveTemplate(copyPath);",
            L"将当前已加载的模板另存为独立副本，不覆盖随程序部署的源模板。",
            L"copyPath：目标模板副本绝对路径（扩展名须与原模板格式一致）。",
            L"在 ReportTemp 目录创建新的模板副本文件并输出路径。",
            "Save",
            false,
            &RunSaveTemplateCopyExample
        },
        {
            L"数据与参数",
            L"绑定 JSON 业务数据并导出 HTML",
            L"report.RegisterData(jsonArray); report.ExportHtml(htmlPath);",
            L"演示如何将业务数组 JSON 字符串传入 Items 数据源并渲染为静态 HTML。",
            L"jsonArray：UTF-8 JSON 数组字符串，键名须匹配模板字段（Name/Quantity/Price/Amount）。",
            L"在临时目录生成 data.html 并在结果区报告实际文件路径与字节长度。",
            "Data",
            false,
            &RunBindJsonDataExample
        },
        {
            L"数据与参数",
            L"传入动态标题参数（SetParameter）",
            L"report.SetParameter(\"Caption\", \"标题文案\");",
            L"向模板参数 Parameters.Caption 传入运行时 UTF-8 标题（不改写模板文件）。",
            L"1. name：模板参数名（Caption）\r\n2. value：UTF-8 参数值",
            L"生成应用新标题后的 parameter.html 并返回文件大小。",
            "Parameter",
            false,
            &RunSetParameterExample
        },
        {
            L"本机打印",
            L"查询系统打印队列",
            L"std::string json = report.Printers();",
            L"枚举当前 Windows 操作系统登记的打印队列列表，无需先加载模板。",
            L"无需额外参数；仅需有效 ArtsReportPrint.dll 路径。",
            L"在结果区以 JSON 格式列出本机打印队列（发现队列不代表设备在线）。",
            "Printers",
            false,
            &RunListPrintersExample
        },
        {
            L"本机打印",
            L"确认后向默认打印机提交打印",
            L"report.Print(L\"\");",
            L"经用户弹窗明确确认后，将加载并绑定数据的销售单提交至系统默认打印队列。",
            L"printerName：可选打印机名称；留空字符串表示使用操作系统默认打印机。",
            L"取消确认则不触发打印；确认后向默认队列提交任务并反馈受理状态。",
            "Print",
            true,
            &RunPrintDefaultQueueExample
        }
    };
    return catalog;
}

void VerifyNativeExamples(const fs::path& directory) {
    const std::wstring results[] = {
        RunLoadTemplateExample(directory),
        RunSaveTemplateCopyExample(directory),
        RunBindJsonDataExample(directory),
        RunSetParameterExample(directory),
        RunExportPdfExample(directory)
    };

    for (const auto& result : results) {
        if (result.empty()) {
            throw std::runtime_error("C++ 无界面示例未返回有效结果。");
        }
    }
}

} // namespace demo::cpp

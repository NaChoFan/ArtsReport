#include "Report.hpp"
#include <iostream>
#include <stdexcept>
#include <utility>

namespace fs = std::filesystem;

// wmain 保留中文路径，SDK 负责将原生接口需要的字符串转换为 UTF-8。
int wmain(int argc, wchar_t* argv[]) {
    if (argc != 4) {
        std::cerr << "用法：artsreport-cpp <原生动态库路径> <输入目录> <输出目录>\n";
        return 2;
    }

    try {
        const fs::path input = argv[2];
        const auto output = fs::absolute(argv[3]);
        const auto html = output / "sales-cpp.html";
        const auto pdf = output / "sales-cpp.pdf";
        for (const auto& path : {html, pdf}) {
            if (fs::exists(fs::symlink_status(path))) {
                throw std::runtime_error("文件已存在，请更换输出目录：" + artsreport::Utf8(path.wstring()));
            }
        }

        // 载入模板，给 Items 明细带传入数组正文。Amount 是整行金额。
        artsreport::Report report{fs::absolute(argv[1])};
        report.Load(input / "hello.artsreport.json");
        auto items = artsreport::ReadUtf8(input / "items.json");
        if (items.find_first_not_of(" \t\r\n") == std::string::npos || items.find('\0') != std::string::npos) {
            throw std::runtime_error("items.json 不能为空或含有零字节。");
        }
        report.RegisterData(std::move(items));
        report.SetParameter("Caption", "销售清单 · C++");

        // 预览与 PDF 共用同一份数据和参数，无需启动桌面宿主或连接打印机。
        fs::create_directories(output);
        report.ExportHtml(html);
        std::cout << "已生成 " << artsreport::Utf8(html.wstring()) << '\n';
        report.ExportPdf(pdf);
        std::cout << "已生成 " << artsreport::Utf8(pdf.wstring()) << '\n';
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "C++ 报表导出失败：" << error.what() << '\n';
        return 1;
    }
}

"""核对各语言绑定和销售示例的公共契约，不加载 DLL、不打开窗口、不提交打印。"""
from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT / "sdk"
DEMO = ROOT / "demo" / "Native"

# C 调用方直接引用正式头文件，其余绑定按导出名查找函数。
BINDINGS = (
    "cpp/Runtime.hpp",
    "rust/Runtime.rs",
    "csharp/Interop/RuntimeMethods.cs",
    "delphi/ArtsReport.pas",
    "eyuyan/ArtsReport.dll.txt",
    "go/runtime_windows_amd64.go",
    "java/artsreport/ArtsReport.java",
    "node/runtime.js",
    "python/artsreport_native/runtime.py",
)

# C++ 和 Rust 的桌面按钮由 test-runtime-windows.ps1 验收。
COMMAND_LINE_DEMOS = (
    "C/main.c",
    "CSharp/Program.cs",
    "Delphi/SalesDelphi.dpr",
    "Eyuyan/SalesEyuyan.e.txt",
    "Go/main_windows_amd64.go",
    "Java/Sales.java",
    "Node/main.js",
    "Python/main.py",
)


def source(path):
    return path.read_text(encoding="utf-8-sig")


class LanguageBindingsTests(unittest.TestCase):
    def test_sdk_exports_match_public_header(self):
        header = source(SDK / "c/include/artsreport_runtime.h")
        declarations = re.sub(r"/\*.*?\*/|//[^\n]*", "", header, flags=re.DOTALL)
        functions = re.findall(r"\b(ar_[a-z0-9_]+)\s*\(", declarations)
        self.assertEqual(14, len(set(functions)), "C ABI v1 的导出数发生变化，请核对所有绑定。")
        self.assertEqual(len(functions), len(set(functions)), "C 头文件存在重复声明。")

        # 匹配动态加载名、带终止符的字节串和 FFI 原型，忽略枚举、注释和本地方法命名。
        for path in BINDINGS:
            with self.subTest(binding=path):
                code = re.sub(r"(?m)^\s*(?://|# ).*$", "", source(SDK / path))
                symbols = set(re.findall(r"""(?:['"]|\s)(ar_[a-z0-9_]+)(?=\\0|['"]|\s*\()""", code))
                self.assertSetEqual(set(functions), symbols)

    def test_sales_demo_contract(self):
        actions = {"pdf", "html", "preview", "design", "script", "print"}
        for path in COMMAND_LINE_DEMOS:
            with self.subTest(demo=path):
                code = source(DEMO / path)
                # 独立操作名排除仅在用法提示中出现的选项，兼容易语言引号。
                values = set(re.findall(r"""['"“]([a-z]+)['"”]""", code))
                self.assertFalse(actions - values, f"缺少操作 {sorted(actions - values)}")
                for field in ("hello.artsreport.json", "items.json", "Items", "Caption"):
                    self.assertIn(field, code)
                # 允许各语言自行选择分支、大小写、下划线和封装层次。
                normalized = code.lower().replace("_", "")
                for operation in ("registerdata|注册数据", "executescript|执行脚本", "export|导出"):
                    self.assertRegex(normalized, operation)


if __name__ == "__main__":
    unittest.main()

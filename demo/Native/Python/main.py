"""从当前目录读销售模板和商品，默认导出 PDF。"""
import argparse
import os
import sys
from pathlib import Path

sdk = Path(os.environ.get("ARTSREPORT_SDK_DIR") or Path(__file__).resolve().parents[3] / "sdk")
sys.path.insert(0, str(sdk / "python"))
from artsreport_native.runtime import AR_DESIGN, AR_DESIGN_SAMPLE, AR_HTML, AR_PDF, AR_PREVIEW, Runtime


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", nargs="?", default="pdf",
                        choices=["pdf", "html", "preview", "design", "script", "print"])
    action = parser.parse_args().action
    runtime = Runtime()
    if action == "script":
        print(runtime.execute_script("return 6*7;"))
        return

    with runtime.create() as report:
        report.load("hello.artsreport.json")
        report.set_parameter("Caption", "销售清单 · Python")
        report.register_data("Items", Path("items.json").read_text(encoding="utf-8-sig"))
        if action == "preview":
            report.show_dialog(AR_PREVIEW, owner=0)
        elif action == "design":
            report.show_dialog(AR_DESIGN, owner=0, flags=AR_DESIGN_SAMPLE)
        elif action == "print":
            report.print()  # 仅显式传入 print 才提交一份。
        else:
            output = f"sales-python.{action}"
            report.prepare()
            report.export_prepared(output, AR_PDF if action == "pdf" else AR_HTML)
            print(output)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, ValueError) as error:
        sys.exit(str(error))

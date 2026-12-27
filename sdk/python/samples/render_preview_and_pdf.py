from __future__ import annotations

import pathlib
import sys

from artsreport_native import ArtsReportNativeClient, NativeCallError, NativeRenderOptions


def main() -> int:
    root = find_repository_root(pathlib.Path(__file__).resolve())
    library_path = sys.argv[1] if len(sys.argv) > 1 else None
    client = ArtsReportNativeClient(library_path)

    template = (root / "samples" / "templates" / "invoice.artsreport.json").read_text(encoding="utf-8")
    data_json = (root / "samples" / "data" / "invoice-items.json").read_text(encoding="utf-8")
    output_dir = root / "artifacts" / "sdk-python"
    output_dir.mkdir(parents=True, exist_ok=True)

    options = NativeRenderOptions("invoice.artsreport.json", "Items")

    print(client.get_printers_json())
    client.render_preview_html(template, data_json, str(output_dir / "preview.html"), options)
    client.export_pdf(template, data_json, str(output_dir / "preview.pdf"), options)
    return 0


def find_repository_root(start: pathlib.Path) -> pathlib.Path:
    for directory in [start.parent, *start.parents]:
        if (directory / "samples" / "templates").exists():
            return directory
    raise RuntimeError("找不到仓库根目录，请从 ArtsReport 仓库内运行示例。")


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except NativeCallError as error:
        print(error, file=sys.stderr)
        raise SystemExit(error.result_code)

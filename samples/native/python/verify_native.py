"""实际Python SDK验收：可从仓库外运行，只查队列、生成预览/PDF，不提交打印。"""
import json
from pathlib import Path
import sys

root = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(root / "sdk" / "python"))
from artsreport_native.client import ArtsReportNativeClient, NativeRenderOptions

if len(sys.argv) != 3:
    raise SystemExit("用法: verify_native.py <原生库绝对路径> <独立输出目录>")

client = ArtsReportNativeClient(str(Path(sys.argv[1]).resolve()))
output = Path(sys.argv[2]).resolve()
printers = json.loads(client.get_printers_json())
assert all(item["name"] and item["status"] == "Unknown" for item in printers)

template = json.dumps({
    "schemaVersion": "1.0", "name": "Python原生调用验收",
    "parameters": [{"name": "Caption", "defaultValue": "模板默认"}],
    "pages": [{"name": "P", "bands": [{"name": "Title", "kind": "ReportTitle", "height": 15,
        "components": [{"$type": "text", "name": "Value", "width": 150, "height": 10, "expression": "[Parameters.Caption]"}]}]}],
}, ensure_ascii=False)
options = NativeRenderOptions(template_file_name="python.artsreport.json", parameters={"Caption": "Python业务参数验收"})
html_path = output / "python-preview.html"
pdf_path = output / "python-preview.pdf"
client.render_preview_html(template, None, str(html_path), options)
assert "Python业务参数验收" in html_path.read_text(encoding="utf-8")
client.export_pdf(template, None, str(pdf_path), options)
with pdf_path.open("rb") as stream:
    assert stream.read(4) == b"%PDF"
print(json.dumps({"configuredQueues": len(printers), "htmlParameters": True, "pdfHeader": True, "pdfBytes": pdf_path.stat().st_size, "printingInvoked": False}))

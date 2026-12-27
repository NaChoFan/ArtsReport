"""真实产品进程的无窗口部署与错误协议验证；不枚举设备或打印。"""
import json
import pathlib
import subprocess
import sys

root = pathlib.Path(__file__).resolve().parents[2]
host = pathlib.Path(sys.argv[1]).resolve()
records = []


def run(name, body, success=False):
    process = subprocess.run([str(host), "--verify-stdin"], input=body, capture_output=True, timeout=90)
    frames = [json.loads(line) for line in process.stdout.decode("utf-8", errors="strict").splitlines()]
    assert len(frames) == 1, (name, frames)
    result = frames[0]
    assert result["version"] == 1 and result["saved"] is False
    assert process.returncode == (0 if success else 1), (name, result, process.returncode)
    assert result["state"] == ("completed" if success else "failed"), (name, result)
    if success:
        assert "真实管道商品" in result["html"] and "真实管道标题" in result["html"]
        assert result["pdfBytes"] > 5 and result["pngBytes"] > 8 and result["pages"] > 0
    records.append({"name": name, "exit": process.returncode, "state": result["state"]})


for file_name in ("sales.artsreport.json", "sales.artsreport.xml", "sales.frx"):
    request = {"version": 1, "templateFileName": file_name,
               "template": (root / "demo/templates" / file_name).read_text(encoding="utf-8-sig"),
               "data": {"Items": [{"Name": "真实管道商品", "Quantity": 2, "Price": 10, "Amount": 20}]},
               "parameters": {"Caption": "真实管道标题"}}
    run(file_name, (json.dumps(request, ensure_ascii=False) + "\n").encode(), True)

for name, body in [
    ("version", '{"version":2}'), ("unknown-field", '{"version":1,"program":"x"}'),
    ("duplicate", '{"version":1,"version":1}'), ("path", '{"version":1,"templateFileName":"../x.json","template":"{}"}'),
    ("unused-scalar-row", '{"version":1,"data":{"Unused":[42]}}'),
    ("unused-nested-field", '{"version":1,"data":{"Unused":[{"Nested":{}}]}}'),
    ("source-case", '{"version":1,"data":{"Items":[],"items":[]}}'),
    ("field-case", '{"version":1,"data":{"Unused":[{"Name":1,"name":2}]}}'),
    ("parameter-case", '{"version":1,"parameters":{"Caption":1,"caption":2}}'),
    ("depth", '[' * 33 + '0' + ']' * 33),
]:
    # 提供合法模板使每项失败发生于目标字段，而不是缺少预览模板。
    if name.startswith("unused") or name.endswith("case"):
        value = json.loads(body)
        value.update({"templateFileName": "sales.artsreport.json", "template": (root / "demo/templates/sales.artsreport.json").read_text(encoding="utf-8-sig")})
        body = json.dumps(value, ensure_ascii=False)
    run(name, (body + "\n").encode())
run("strict-utf8", b'\xff\n')
run("missing-lf", b'{"version":1}')
run("bounded-error", ('{"version":1,"' + 'x' * (16 * 1024 * 1024 - 30) + '":0}\n').encode())
run("frame-size", b'x' * (16 * 1024 * 1024 + 1) + b'\n')
result = {"checks": len(records), "passed": True, "uiOpened": False, "printSubmitted": False, "records": records}
if len(sys.argv) > 2:
    pathlib.Path(sys.argv[2]).write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"PASS: {len(records)} actual DesktopHost process protocol/render cases; no UI or print.")

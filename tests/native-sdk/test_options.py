"""验证SDK只编码显式选项，不加载原生库、不调用打印机。"""
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "sdk" / "python"))
from artsreport_native.client import NativePrintOptions, NativeRenderOptions


class NativeOptionsTests(unittest.TestCase):
    def test_unspecified_print_options_do_not_send_null(self):
        self.assertEqual({}, json.loads(NativePrintOptions().to_json()))

    def test_explicit_false_and_zero_are_not_omitted(self):
        self.assertEqual({"copies": 0, "duplex": False}, json.loads(NativePrintOptions(copies=0, duplex=False).to_json()))

    def test_parameters_keep_unicode_and_explicit_null_values(self):
        value = json.loads(NativeRenderOptions(template_file_name="业务.frx", parameters={"Caption": "业务标题", "Optional": None}).to_json())
        self.assertEqual({"templateFileName": "业务.frx", "parameters": {"Caption": "业务标题", "Optional": None}}, value)


if __name__ == "__main__":
    unittest.main()

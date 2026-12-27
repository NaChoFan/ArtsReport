"""交付清单的文件级回归；只使用临时夹具，不发布程序、不调用打印。"""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "scripts" / "write-release-manifest.ps1"
PWSH = shutil.which("pwsh")
TEST_TEMP = ROOT / ".artifacts" / "delivery-tests"


def workspace_temp(prefix):
    """清理前验证临时目录只在本仓库隔离测试根中，避免系统临时目录权限与宽泛递归删除。"""
    if not TEST_TEMP.parent.resolve().is_relative_to(ROOT.resolve()):
        raise AssertionError("临时目录父路径越出仓库")
    TEST_TEMP.mkdir(parents=True, exist_ok=True)
    if not TEST_TEMP.resolve().is_relative_to(ROOT.resolve()):
        raise AssertionError("临时目录根越出仓库")
    result = tempfile.TemporaryDirectory(prefix=prefix, dir=TEST_TEMP)
    if not Path(result.name).resolve().is_relative_to(TEST_TEMP.resolve()):
        raise AssertionError("临时目标越出测试根")
    return result


@unittest.skipUnless(PWSH, "交付清单验证需要PowerShell 7")
class DeliveryManifestTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.suite = workspace_temp("artsreport-delivery-")
        cls.base = Path(cls.suite.name) / "baseline"
        cls.base.mkdir()
        (cls.base / "app.dll").write_bytes(b"managed-fixture")
        (cls.base / "app.xml").write_text("<docs/>", encoding="utf-8")
        (cls.base / "symbols.pdb").write_bytes(b"symbols-fixture")
        nested = cls.base / "resources"
        nested.mkdir()
        (nested / "delivery-manifest.json").write_text("resource", encoding="utf-8")
        result = cls.run_script(cls.base)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)

    @classmethod
    def tearDownClass(cls):
        cls.suite.cleanup()

    @staticmethod
    def run_script(directory, *options):
        return subprocess.run(
            [PWSH, "-NoProfile", "-NonInteractive", "-File", str(SCRIPT),
             "-PackageDirectory", str(directory), *options],
            capture_output=True, text=True, encoding="utf-8", timeout=120)

    def setUp(self):
        self.case = workspace_temp("artsreport-delivery-case-")
        self.directory = Path(self.case.name) / "package"
        shutil.copytree(self.base, self.directory)

    def tearDown(self):
        self.case.cleanup()

    def mutate_manifest(self, change):
        path = self.directory / "delivery-manifest.json"
        document = json.loads(path.read_text(encoding="utf-8-sig"))
        change(document)
        path.write_text(json.dumps(document), encoding="utf-8")

    def assert_rejected(self):
        result = self.run_script(self.directory, "-Verify")
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)

    def test_valid_package_includes_xml_pdb_and_nested_manifest(self):
        result = self.run_script(self.directory, "-Verify")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        document = json.loads((self.directory / "delivery-manifest.json").read_text(encoding="utf-8-sig"))
        self.assertEqual(4, len(document["files"]))
        self.assertTrue(document["sourceAtManifestTime"]["fingerprint"])

    def test_payload_tampering_is_detected(self):
        (self.directory / "app.dll").write_bytes(b"changed-fixture")
        self.assert_rejected()

    def test_missing_file_is_detected(self):
        (self.directory / "app.xml").unlink()
        self.assert_rejected()

    def test_extra_file_is_detected(self):
        (self.directory / "old.dll").write_bytes(b"old-fixture")
        self.assert_rejected()

    def test_cannot_reseal_existing_manifest(self):
        result = self.run_script(self.directory)
        self.assertNotEqual(0, result.returncode)

    def test_paths_cannot_escape_or_alias(self):
        for path in ("../outside", "/absolute", "C:/outside", "resources\\file", "a//b", "./app.dll"):
            with self.subTest(path=path):
                self.mutate_manifest(lambda doc: doc["files"][0].update(path=path))
                self.assert_rejected()

    def test_case_duplicate_paths_are_rejected(self):
        self.mutate_manifest(lambda doc: doc["files"].append(dict(doc["files"][0], path="APP.DLL")))
        self.assert_rejected()

    def test_schema_and_integer_length_are_checked(self):
        self.mutate_manifest(lambda doc: doc.update(schemaVersion="1"))
        self.assert_rejected()
        self.mutate_manifest(lambda doc: (doc.update(schemaVersion=1), doc["files"][0].update(length="15")))
        self.assert_rejected()

    def test_native_requires_explicit_matching_origin(self):
        package = Path(self.case.name) / "native-package"
        native = Path(self.case.name) / "native-source"
        (package / "Cpp").mkdir(parents=True)
        native.mkdir()
        for name in ("ArtsReportPrint.dll", "libSkiaSharp.dll", "libHarfBuzzSharp.dll"):
            (native / name).write_bytes(b"native-fixture")
            shutil.copy2(native / name, package / "Cpp" / name)
        self.assertNotEqual(0, self.run_script(package).returncode)
        (package / "Cpp" / "ArtsReportPrint.dll").write_bytes(b"wrong-native")
        self.assertNotEqual(0, self.run_script(package, "-NativeSourceDirectory", str(native)).returncode)
        shutil.copy2(native / "ArtsReportPrint.dll", package / "Cpp" / "ArtsReportPrint.dll")
        result = self.run_script(package, "-NativeSourceDirectory", str(native))
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(0, self.run_script(package, "-Verify").returncode)

    def test_native_metadata_cannot_be_invented(self):
        self.mutate_manifest(lambda doc: doc.update(native={"assurance": "fully-certified", "files": []}))
        self.assert_rejected()

    def test_publish_requires_native_choice_before_writing(self):
        for script in (ROOT / "demo" / "publish.ps1", ROOT / "demo" / "Cpp" / "build.ps1"):
            with self.subTest(script=script.name):
                output = Path(self.case.name) / script.parent.name / "not-created"
                result = subprocess.run([PWSH, "-NoProfile", "-NonInteractive", "-File", str(script),
                    "-OutputDirectory", str(output)], capture_output=True, timeout=30)
                self.assertNotEqual(0, result.returncode)
                self.assertIn(b"NativeDirectory", result.stdout + result.stderr)
                self.assertFalse(output.exists())

    def test_source_identity_distinguishes_clean_and_dirty(self):
        source = Path(self.case.name) / "source"
        source.mkdir()
        subprocess.run(["git", "init", "-q", str(source)], check=True, capture_output=True)
        subprocess.run(["git", "-C", str(source), "config", "user.email", "fixture@example.invalid"], check=True)
        subprocess.run(["git", "-C", str(source), "config", "user.name", "fixture"], check=True)
        (source / "input.txt").write_text("original", encoding="utf-8")
        subprocess.run(["git", "-C", str(source), "add", "input.txt"], check=True)
        subprocess.run(["git", "-C", str(source), "commit", "-qm", "fixture"], check=True, capture_output=True)
        environment = dict(os.environ, ARTSREPORT_SOURCE_FIXTURE=str(source),
            ARTSREPORT_MODULE_FIXTURE=str(ROOT / "scripts" / "ReleasePackage.psm1"))
        command = "Import-Module $env:ARTSREPORT_MODULE_FIXTURE; Get-ReleaseSourceIdentity $env:ARTSREPORT_SOURCE_FIXTURE | ConvertTo-Json"
        def identity():
            result = subprocess.run([PWSH, "-NoProfile", "-NonInteractive", "-Command", command],
                env=environment, capture_output=True, text=True, encoding="utf-8", timeout=30)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            return json.loads(result.stdout)
        clean = identity()
        self.assertFalse(clean["gitDirty"])
        (source / "input.txt").write_text("changed", encoding="utf-8")
        dirty = identity()
        self.assertTrue(dirty["gitDirty"])
        self.assertNotEqual(clean["fingerprint"], dirty["fingerprint"])


if __name__ == "__main__":
    unittest.main()

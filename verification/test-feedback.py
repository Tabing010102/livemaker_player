"""Small analysis regressions; LM_TEST_OUTPUT must point to workspace-level scratch."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
import zipfile

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("feedback", Path(__file__).with_name("analyze-feedback.py"))
feedback = importlib.util.module_from_spec(spec)
spec.loader.exec_module(feedback)


class FeedbackTests(unittest.TestCase):
    def setUp(self):
        root = Path(os.environ["LM_TEST_OUTPUT"])
        root.mkdir(parents=True, exist_ok=True)
        self.scratch = tempfile.TemporaryDirectory(dir=root)
        self.zip = Path(self.scratch.name) / "feedback.zip"

    def tearDown(self):
        self.scratch.cleanup()

    def fixture(self, missing=False, malicious=False, version=1):
        manifest = json.dumps({"version": version, "kitId": "test", "experiments": [{"id": "probe", "slot": 10, "automatic": True}]}).encode()
        plan = [{"id": "auto", "title": "测试", "references": ["probe"]}]
        state = {"schema": 2, "dryRun": True, "kitSha256": hashlib.sha256(manifest).hexdigest(), "steps": {
            "auto": {"status": "completed", "directory": "steps/auto/1", "answers": [{"question": "一致？", "answer": "4", "note": "演练"}],
                     "runs": [{"name": "player", "path": "player", "expected": ["host.json"]}],
                     "comparisons": [{"path": "compare/report.json", "slot": None}]}}}
        report = {"kitId": "test", "equal": False, "complete": True, "comparedValues": 2,
                  "differences": [{"key": "slot/10/a"}, {"key": "slot/11/b"}],
                  "images": [{"differentPixels": 3}, {"differentPixels": 0}], "errors": []}
        with zipfile.ZipFile(self.zip, "w") as archive:
            archive.writestr("kit-manifest.json", manifest)
            archive.writestr("guide-steps.json", json.dumps(plan))
            archive.writestr("progress.json", json.dumps(state))
            archive.writestr("steps/auto/1/compare/report.json", json.dumps(report))
            if not missing:
                archive.writestr("steps/auto/1/player/host.json", "{}")
            if malicious:
                archive.writestr("../outside.txt", "must never extract")

    def test_dry_run_answers_and_per_experiment_comparisons_are_preserved(self):
        self.fixture()
        result = feedback.analyze(self.zip)
        self.assertTrue(result["dryRun"])
        self.assertEqual([], result["missing"])
        self.assertEqual("演练", result["steps"][0]["answers"][0]["note"])
        comparison = result["steps"][0]["comparisons"][0]
        self.assertFalse(comparison["equal"])
        self.assertTrue(comparison["complete"])
        self.assertEqual(1, comparison["changedImages"])
        self.assertEqual(1, result["experiments"][0]["comparisons"][0]["variableDifferences"])
        self.assertIn("演练不证明原版", feedback.markdown(result))

    def test_unsupported_kit_version_is_rejected(self):
        for version in (2, "1", True, None):
            with self.subTest(version=version):
                self.fixture(version=version)
                with self.assertRaisesRegex(ValueError, "Unsupported kit manifest version"):
                    feedback.analyze(self.zip)

    def test_missing_file_in_completed_step_is_not_silently_accepted(self):
        self.fixture(missing=True)
        self.assertEqual(["steps/auto/1/player/host.json"], feedback.analyze(self.zip)["missing"])

    def test_untrusted_zip_paths_are_rejected_without_extraction(self):
        self.fixture(malicious=True)
        with self.assertRaisesRegex(ValueError, "Unsafe ZIP entry"):
            feedback.analyze(self.zip)

    def test_native_cp932_tail_maps_source_line_to_all_matching_commands(self):
        self.fixture()
        with zipfile.ZipFile(self.zip, "a") as archive:
            archive.writestr("steps/auto/1/player/probe-livelog.txt", "# LiveLogInit\r\n00000001 : テスト.lsb(9)\r\n# LiveLogFinal\r\n".encode("cp932"))
            archive.writestr("steps/auto/1/player/command-map.json", json.dumps({"schema": 1, "scripts": {
                "テスト.lsb": [{"line": 9, "index": 7, "type": "ImgNew"}, {"line": 10, "index": 8, "type": "Wait"}]}}))
        result = feedback.analyze(self.zip)
        log = result["steps"][0]["nativeLogs"][0]
        self.assertEqual("テスト.lsb", log["page"])
        self.assertEqual([{"line": 9, "index": 7, "type": "ImgNew"}], log["commands"])
        self.assertTrue(log["finalSeen"])
        self.assertIn("pc=7 ImgNew", feedback.markdown(result))

    def test_predecoded_tail_is_used_when_original_log_is_unavailable(self):
        self.fixture()
        with zipfile.ZipFile(self.zip, "a") as archive:
            archive.writestr("steps/auto/1/player/last-command.json", json.dumps({"lastRaw": "00000001 : p.lsb(0)",
                "finalSeen": False, "commands": [{"line": 0, "index": 0, "type": "Terminate"}]}))
        self.assertIn("pc=0 Terminate", feedback.markdown(feedback.analyze(self.zip)))

    def test_focused_component_probe_preserves_question_and_native_tail(self):
        with zipfile.ZipFile(self.zip, 'w') as archive:
            archive.writestr('session.json', json.dumps({'schema': 1, 'dryRun': False}))
            archive.writestr('summary.json', json.dumps([{'id': 'gal-full', 'title': 'GAL', 'status': 'recorded',
                'question': '1 BEFORE / 2 AFTER OUR / 3 AFTER SAMPLE / 4 unsure', 'answer': '3'}]))
            for name in ('host.json', 'answer.json', 'command-map.json'):
                archive.writestr('gal-full/' + name, '{}')
            for name in ('dbglog.txt', 'probe-livelog.txt'):
                archive.writestr('gal-full/' + name, '00000001 : probe.lsb(9)\r\n# LiveLogFinal\r\n')
            archive.writestr('gal-full/last-command.json', json.dumps({'lastRaw': '00000001 : probe.lsb(9)',
                'finalSeen': True, 'commands': [{'index': 9, 'line': 9, 'type': 'Terminate'}]}))
        result = feedback.analyze(self.zip)
        self.assertFalse(result['missing'])
        self.assertFalse(result['integrityErrors'])
        self.assertIn('pc=9 Terminate', feedback.markdown(result))
        self.assertIn('3 AFTER SAMPLE', feedback.markdown(result))


if __name__ == "__main__":
    unittest.main()

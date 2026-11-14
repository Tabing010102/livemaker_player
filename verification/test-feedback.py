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

    def fixture(self, missing=False, malicious=False):
        manifest = json.dumps({"Experiments": [{"Id": "probe", "Slot": 10, "Automatic": True}]}).encode()
        plan = [{"id": "auto", "title": "测试", "references": ["probe"]}]
        state = {"schema": 2, "dryRun": True, "kitSha256": hashlib.sha256(manifest).hexdigest(), "steps": {
            "auto": {"status": "completed", "directory": "steps/auto/1", "answers": [{"question": "一致？", "answer": "4", "note": "演练"}],
                     "runs": [{"name": "player", "path": "player", "expected": ["host.json"]}],
                     "comparisons": [{"path": "compare/report.json", "slot": None}]}}}
        report = {"Equal": True, "Complete": True, "ComparedValues": 1, "Differences": [], "Images": [], "Errors": []}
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
        self.assertEqual(0, result["experiments"][0]["comparisons"][0]["variableDifferences"])
        self.assertIn("演练不证明原版", feedback.markdown(result))

    def test_missing_file_in_completed_step_is_not_silently_accepted(self):
        self.fixture(missing=True)
        self.assertEqual(["steps/auto/1/player/host.json"], feedback.analyze(self.zip)["missing"])

    def test_untrusted_zip_paths_are_rejected_without_extraction(self):
        self.fixture(malicious=True)
        with self.assertRaisesRegex(ValueError, "Unsafe ZIP entry"):
            feedback.analyze(self.zip)


if __name__ == "__main__":
    unittest.main()

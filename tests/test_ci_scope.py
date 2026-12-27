import importlib.util
import os
from pathlib import Path
import subprocess
import unittest

import yaml


ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("ci_scope", ROOT / "tools/ci_scope.py")
ci_scope = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ci_scope)


class ScopeTests(unittest.TestCase):
    def test_prose_is_not_embedded_help_or_a_fixture(self):
        docs = ["docs/design.md", "README.md", ".github/agents/issue-scribe.agent.md"]
        self.assertEqual("docs", ci_scope.classify(docs))
        self.assertEqual("help", ci_scope.classify(docs + ["src/Kenny.Core/Help/Content/en/inbox.md"]))
        self.assertEqual("full", ci_scope.classify(docs + ["docs/context.example.json"]))

    def test_presentation_scopes_combine_but_access_broadens(self):
        display = ["src/Kenny.Web/DateDisplay.cs", "tests/Kenny.Tests/Web/AboutTests.cs"]
        self.assertEqual("display", ci_scope.classify(display))
        self.assertEqual("ui-copy", ci_scope.classify(display + ["src/Kenny.Web/Resources/Messages.resx"]))
        self.assertEqual("solution", ci_scope.classify(display + ["src/Kenny.Core/Access/AccountService.cs"]))

    def test_unknown_and_delivery_inputs_are_never_fast(self):
        self.assertEqual("full", ci_scope.classify([]))
        for path in ["Dockerfile", "Directory.Packages.props", ".github/workflows/build.yml",
                     "src/Kenny.Core/Data/Migrations/new.cs", "new-component/README.md",
                     "src/Kenny.Web/Program.cs", "tools/new\nREADME.md"]:
            with self.subTest(path=path):
                self.assertEqual("full", ci_scope.classify(["README.md", path]))

    def run_gate(self, **env):
        workflow = yaml.safe_load((ROOT / ".github/workflows/ci.yml").read_text())
        gate, = workflow["jobs"]["gate"]["steps"]
        return subprocess.run(["bash", "-eu", "-c", gate["run"]], env=os.environ | env,
                              capture_output=True, text=True, check=False)

    def test_gate_names_a_cancelled_validation_instead_of_missing_tests(self):
        # A release PR merged mid-run: the tests passed, the queued image job was cancelled.
        result = self.run_gate(BASE="main", SCOPE="full", CHANGES="success", BUILD="cancelled",
                               TESTS_PASSED="true", IMAGE_PASSED="")
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Validation was cancelled", result.stdout)

    def test_gate_distinguishes_intentional_skips_from_missing_evidence(self):
        baseline = dict(BASE="dev", SCOPE="docs", CHANGES="success", BUILD="skipped",
                        TESTS_PASSED="", IMAGE_PASSED="")
        for overrides, expected in [
            ({}, True),
            ({"CHANGES": "skipped"}, False),  # fork
            ({"CHANGES": "cancelled"}, False),
            ({"SCOPE": ""}, False),
            ({"SCOPE": "help"}, False),
            ({"SCOPE": "solution", "BUILD": "success"}, False),
            ({"SCOPE": "ui-copy", "BUILD": "success", "TESTS_PASSED": "true"}, True),
            ({"BASE": "main"}, False),
            ({"BASE": "main", "SCOPE": "full", "BUILD": "success", "TESTS_PASSED": "true"}, False),
            ({"BASE": "main", "SCOPE": "full", "BUILD": "success", "TESTS_PASSED": "true", "IMAGE_PASSED": "true"}, True),
        ]:
            with self.subTest(overrides=overrides):
                result = self.run_gate(**baseline | overrides)
                self.assertEqual(expected, result.returncode == 0, result.stdout + result.stderr)

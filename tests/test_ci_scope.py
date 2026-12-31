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
        docs = ["docs/design.md", "README.md", ".github/copilot-instructions.md"]
        self.assertEqual("docs", ci_scope.classify(docs))
        self.assertEqual("help", ci_scope.classify(docs + ["src/Kenny.Core/Help/Content/en/inbox.md"]))
        self.assertEqual("full", ci_scope.classify(docs + ["docs/context.example.json"]))

    def test_product_page_is_docs_only(self):
        self.assertEqual("docs", ci_scope.classify(["site/index.html", "site/assets/img/a.webp", "site/tools/x.sh"]))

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

    def test_solution_changes_run_only_the_touched_test_namespaces(self):
        self.assertEqual(["Tags", "Web"], ci_scope.namespaces(
            ["src/Kenny.Core/Tags/TagCatalog.cs", "src/Kenny.Web/Components/Pages/Tags.razor", "README.md"]))
        self.assertEqual(["Jobs"], ci_scope.namespaces(["tests/Kenny.Tests/Jobs/JobTests.cs"]))
        self.assertEqual(["Help", "Web"], ci_scope.namespaces(["src/Kenny.Core/Help/Content/en/inbox.md"]))
        self.assertEqual(["Rules", "Web"], ci_scope.namespaces(
            ["src/Kenny.Core/Rules/Rule.cs", "src/Kenny.Web/DateDisplay.cs"]))

    def test_unmapped_solution_changes_fall_back_to_the_whole_suite(self):
        for path in ["tests/Kenny.Tests/Tools.cs", "src/Kenny.Core/Documents/Document.cs"]:
            with self.subTest(path=path):
                self.assertIsNone(ci_scope.namespaces(["src/Kenny.Core/Tags/TagCatalog.cs", path]))

    def test_gate_distinguishes_intentional_skips_from_missing_evidence(self):
        workflow = yaml.safe_load((ROOT / ".github/workflows/ci.yml").read_text())
        gate, = workflow["jobs"]["gate"]["steps"]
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
            ({"BASE": "main", "SCOPE": "full", "BUILD": "skipped"}, True),
            ({"BASE": "main", "SCOPE": "full", "BUILD": "success", "TESTS_PASSED": "true", "IMAGE_PASSED": "true"}, False),
            ({"BASE": "main", "SCOPE": "solution", "BUILD": "skipped"}, False),
        ]:
            with self.subTest(overrides=overrides):
                result = subprocess.run(["bash", "-eu", "-c", gate["run"]], env=os.environ | baseline | overrides,
                                        capture_output=True, text=True, check=False)
                self.assertEqual(expected, result.returncode == 0, result.stdout + result.stderr)

    def test_ui_copy_scope_selects_ai_settings_and_usage_regressions(self):
        workflow = yaml.safe_load((ROOT / ".github/workflows/build.yml").read_text())
        steps = workflow["jobs"]["test"]["steps"]
        runner, = (step for step in steps if step.get("name") == "Run the solution tests")
        self.assertIn("ui-copy) filter=(--filter-trait Area=ui-copy Area=display Area=help)", runner["run"])
        settings = (ROOT / "tests/Kenny.Tests/Web/AiSettingsTests.cs").read_text()
        usage = (ROOT / "tests/Kenny.Tests/Web/SettingsTests.cs").read_text()
        self.assertIn('[Trait("Area", "ui-copy")]\npublic sealed class AiSettingsTests', settings)
        self.assertIn('[Fact, Trait("Area", "ui-copy")]\n    public async Task Settings_usage_shows_the_current_daily_limit', usage)

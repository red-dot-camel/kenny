import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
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
        self.assertIn("ui-copy) legacy=(--filter-trait Area=ui-copy Area=display Area=help)", runner["run"])
        settings = (ROOT / "tests/Kenny.Tests/Web/AiSettingsTests.cs").read_text()
        usage = (ROOT / "tests/Kenny.Tests/Web/SettingsTests.cs").read_text()
        self.assertIn('[Trait("Area", "ui-copy")]\npublic sealed class AiSettingsTests', settings)
        self.assertIn('[Fact, Trait("Area", "ui-copy")]\n    public async Task Settings_usage_shows_the_current_daily_limit', usage)


class TestProfileSelectionTests(unittest.TestCase):
    """The profile each trigger runs, with stand-ins for dotnet, tools/test.sh and tools/ci_scope.py."""

    def run_step(self, areas="", **env):
        workflow = yaml.safe_load((ROOT / ".github/workflows/build.yml").read_text())
        step, = (s for s in workflow["jobs"]["test"]["steps"] if s.get("name") == "Run the solution tests")
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "tools").mkdir()
            (root / "tools/test.sh").write_text('echo "test.sh $*"\n')
            (root / "tools/ci_scope.py").write_text(f'print("{areas}")\n')
            (root / "bin").mkdir()
            (root / "bin/dotnet").write_text('echo "dotnet $*"\n')
            (root / "bin/dotnet").chmod(0o755)
            (root / "tools/test.sh").chmod(0o755)
            github_env = root / "env"
            result = subprocess.run(
                ["bash", "-eu", "-c", step["run"]], cwd=root, capture_output=True, text=True, check=False,
                env={"PATH": f"{root / 'bin'}:{os.environ['PATH']}", "KENNY_TEST_TMP": temp, "GITHUB_ENV": str(github_env),
                     "RELEASE": "", "DISPATCH_PROFILE": "", "SCOPE": "full", "GITHUB_EVENT_NAME": "push"} | env)
            self.assertEqual(0, result.returncode, result.stderr)
            return result.stdout, github_env.read_text()

    def test_release_and_manual_runs_are_full_and_a_dev_merge_is_essential(self):
        self.assertIn("test.sh full --no-build", self.run_step(RELEASE="true", GITHUB_EVENT_NAME="workflow_dispatch")[0])
        self.assertIn("test.sh full --no-build", self.run_step(GITHUB_EVENT_NAME="workflow_dispatch", DISPATCH_PROFILE="full")[0])
        self.assertIn("test.sh essential --no-build", self.run_step(GITHUB_EVENT_NAME="workflow_dispatch", DISPATCH_PROFILE="essential")[0])
        self.assertIn("test.sh essential --no-build", self.run_step()[0])

    def test_a_release_ignores_a_requested_essential_profile(self):
        self.assertIn("test.sh full --no-build", self.run_step(RELEASE="true", DISPATCH_PROFILE="essential")[0])

    def test_pull_requests_run_the_profile_their_change_needs(self):
        pull = {"GITHUB_EVENT_NAME": "pull_request"}
        self.assertIn("test.sh full --no-build", self.run_step(**pull)[0])  # shared infrastructure
        self.assertIn("test.sh full --no-build", self.run_step(SCOPE="solution", **pull)[0])  # unmapped shared code
        stdout, env = self.run_step(areas="Transfer Web", SCOPE="solution", **pull)
        self.assertIn("test.sh essential --no-build --also Transfer Web", stdout)
        self.assertIn("TEST_PROFILE=essential plus extended Transfer Web", env)
        stdout, _ = self.run_step(SCOPE="display", **pull)
        self.assertIn("dotnet test --no-build --minimum-expected-tests 1 --fail-skips on --filter-trait Area=display", stdout)


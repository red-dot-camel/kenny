import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("release_version", ROOT / "tools/release-version.py")
release_version = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(release_version)


class ReleaseVersionTests(unittest.TestCase):
    def test_semver_parsing_accepts_stable_and_prerelease_values(self):
        self.assertEqual((0, 7, 1), release_version.parse_version("0.7.1"))
        self.assertEqual((0, 7, 1), release_version.parse_version("v0.7.1-rc.1"))
        with self.assertRaises(release_version.ReleaseVersionError):
            release_version.parse_version("release-seven")

    def test_commit_classification_prefers_breaking_then_feature_then_fix(self):
        self.assertEqual("major", release_version.classify_commit(
            "feat!: Replace the release format\n\nBREAKING CHANGE: owners must approve."
        ))
        self.assertEqual("minor", release_version.classify_commit("feat(release): Add automatic tagging"))
        self.assertEqual("patch", release_version.classify_commit("fix(release): Preserve the tested digest"))
        self.assertEqual("patch", release_version.classify_commit("Unconventional release cleanup"))

    def test_next_version_applies_each_semver_bump(self):
        self.assertEqual("1.0.0", release_version.next_version("0.7.0", "major"))
        self.assertEqual("0.8.0", release_version.next_version("0.7.0", "minor"))
        self.assertEqual("0.7.1", release_version.next_version("0.7.0", "patch"))
        self.assertEqual("0.7.0", release_version.next_version("0.7.0", "none"))

    def test_latest_stable_tag_is_numeric_not_lexical(self):
        tags = "v0.9.0\nv0.10.0\nv0.11.0-rc.1\n"
        with patch.object(release_version, "command", return_value=tags):
            self.assertEqual("v0.10.0", release_version.latest_stable_tag())

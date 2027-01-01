import importlib.util
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("capture_flush_benchmark", ROOT / "tools/capture-flush-benchmark.py")
benchmark = importlib.util.module_from_spec(spec)
spec.loader.exec_module(benchmark)


class CaptureFlushBenchmarkTests(unittest.TestCase):
    def test_command_reports_both_modes_and_cleans_up(self):
        with tempfile.TemporaryDirectory() as parent:
            result = subprocess.run(
                [sys.executable, str(ROOT / "tools/capture-flush-benchmark.py"), parent,
                 "--pages", "1", "--page-mib", "1", "--runs", "1"],
                capture_output=True, text=True, check=True,
            )
            self.assertIn("per-page: median", result.stdout)
            self.assertIn("batch: median", result.stdout)
            self.assertIn("confirmation only after", result.stdout)
            self.assertEqual([], list(Path(parent).iterdir()))

    def test_command_refuses_a_nonempty_directory(self):
        with tempfile.TemporaryDirectory() as parent:
            sentinel = Path(parent) / "existing"
            sentinel.write_bytes(b"keep")
            result = subprocess.run(
                [sys.executable, str(ROOT / "tools/capture-flush-benchmark.py"), parent],
                capture_output=True, text=True, check=False,
            )
            self.assertNotEqual(0, result.returncode)
            self.assertIn("must be empty", result.stderr)
            self.assertEqual(b"keep", sentinel.read_bytes())

    def test_both_modes_write_synthetic_files_without_touching_existing_content(self):
        with tempfile.TemporaryDirectory() as parent:
            sentinel = Path(parent) / "existing"
            sentinel.write_bytes(b"keep")
            for batch in (False, True):
                with self.subTest(batch=batch):
                    self.assertGreaterEqual(benchmark.measure(parent, b"synthetic", 3, batch), 0)
                    self.assertEqual(b"keep", sentinel.read_bytes())
                    self.assertEqual([sentinel], list(Path(parent).iterdir()))

    def test_flush_failure_is_not_reported_as_a_measurement(self):
        with tempfile.TemporaryDirectory() as parent:
            for batch in (False, True):
                with self.subTest(batch=batch):
                    with patch.object(benchmark.os, "fsync", side_effect=[None, OSError("flush failed")]):
                        with self.assertRaisesRegex(OSError, "flush failed"):
                            benchmark.measure(parent, b"synthetic", 1, batch)
                    self.assertEqual([], list(Path(parent).iterdir()))

    def test_batch_and_per_page_wait_for_file_flush_before_publication(self):
        real_sync = os.fsync
        real_rename = Path.rename
        for batch, expected in (
            (False, ["directory", "file", "rename", "directory", "file", "rename", "directory"]),
            (True, ["directory", "file", "file", "rename", "rename", "directory"]),
        ):
            events = []

            def sync(descriptor):
                events.append("directory" if stat.S_ISDIR(os.fstat(descriptor).st_mode) else "file")
                real_sync(descriptor)

            def rename(path, target):
                events.append("rename")
                return real_rename(path, target)

            with self.subTest(batch=batch), tempfile.TemporaryDirectory() as parent:
                with patch.object(benchmark.os, "fsync", side_effect=sync), patch.object(Path, "rename", rename):
                    benchmark.measure(parent, b"synthetic", 2, batch)
                self.assertEqual(expected, events)


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3
"""Compare synthetic per-page and batch durability costs on a chosen filesystem."""

import argparse
import os
from pathlib import Path
import statistics
import tempfile
import time


def flush_directory(path):
    descriptor = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(descriptor)
    finally:
        os.close(descriptor)


def measure(parent, payload, pages, batch):
    started = time.monotonic_ns()
    with tempfile.TemporaryDirectory(prefix="kenny-flush-", dir=parent) as folder_name:
        folder = Path(folder_name)
        flush_directory(parent)
        files = []
        try:
            for number in range(pages):
                temporary = folder / f".tmp-{number}"
                target = folder / f"page-{number}"
                stream = temporary.open("xb")
                files.append(stream)
                stream.write(payload)
                if not batch:
                    stream.flush()
                    os.fsync(stream.fileno())
                    stream.close()
                    temporary.rename(target)
                    flush_directory(folder)
            if batch:
                for stream in files:
                    stream.flush()
                    os.fsync(stream.fileno())
                    stream.close()
                for number in range(pages):
                    (folder / f".tmp-{number}").rename(folder / f"page-{number}")
                flush_directory(folder)
            elapsed = (time.monotonic_ns() - started) / 1_000_000
            for number in range(pages):
                if (folder / f"page-{number}").read_bytes() != payload:
                    raise OSError("Synthetic page verification failed.")
            return elapsed
        finally:
            for stream in files:
                stream.close()


def positive_bounded(maximum):
    def parse(value):
        result = int(value)
        if not 1 <= result <= maximum:
            raise argparse.ArgumentTypeError(f"Must be between 1 and {maximum}.")
        return result
    return parse


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="existing writable directory on the filesystem to measure")
    parser.add_argument("--pages", type=positive_bounded(50), default=5)
    parser.add_argument("--page-mib", type=positive_bounded(16), default=1)
    parser.add_argument("--runs", type=positive_bounded(20), default=3)
    args = parser.parse_args()
    if not args.directory.is_dir():
        parser.error("The benchmark directory must already exist.")
    if any(args.directory.iterdir()):
        parser.error("The benchmark directory must be empty.")
    if not hasattr(os, "O_DIRECTORY"):
        parser.error("This benchmark requires POSIX directory fsync support.")
    payload = os.urandom(args.page_mib * 1024 * 1024)
    results = {"per-page": [], "batch": []}
    for iteration in range(args.runs):
        order = ("per-page", "batch") if iteration % 2 == 0 else ("batch", "per-page")
        for mode in order:
            results[mode].append(measure(args.directory, payload, args.pages, mode == "batch"))
    print(f"Synthetic pages: {args.pages}, MiB per page: {args.page_mib}, runs per mode: {args.runs}")
    for mode, samples in results.items():
        print(f"{mode}: median {statistics.median(samples):.1f} ms, "
              f"range {min(samples):.1f}-{max(samples):.1f} ms per batch")
    print("Batch timing permits confirmation only after all pages and directory entries are flushed.")


if __name__ == "__main__":
    main()

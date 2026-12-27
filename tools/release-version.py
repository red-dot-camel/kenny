#!/usr/bin/env python3
"""Suggest the next Kenny semantic version from the latest stable release tag."""

import argparse
import re
import subprocess
import sys


SEMVER = re.compile(
    r"^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)"
    r"(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$"
)
STABLE = re.compile(r"^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$")


class ReleaseVersionError(Exception):
    """The release version cannot be determined safely."""


def command(args):
    result = subprocess.run(args, capture_output=True, text=True, check=False)
    if result.returncode:
        raise ReleaseVersionError(result.stderr.strip() or "git command failed")
    return result.stdout


def parse_version(value):
    match = SEMVER.fullmatch(value)
    if not match:
        raise ReleaseVersionError(f"Invalid semantic version: {value}")
    parts = value.removeprefix("v").split("-", 1)[0].split(".")
    return tuple(int(part) for part in parts)


def latest_stable_tag(revision="HEAD"):
    del revision
    tags = command(["git", "tag", "--list", "v*"]).splitlines()
    stable = [(parse_version(tag), tag) for tag in tags if STABLE.fullmatch(tag)]
    if not stable:
        raise ReleaseVersionError("No stable v<major>.<minor>.<patch> tag is reachable")
    return max(stable, key=lambda item: item[0])[1]


def classify_commit(message):
    text = message.strip()
    first = text.splitlines()[0] if text else ""
    if re.search(r"BREAKING[ -]CHANGE|^[^\n]+!:", text, re.MULTILINE):
        return "major"
    if re.match(r"^feat(?:\([^)\n]+\))?!?:", first, re.IGNORECASE):
        return "minor"
    if re.match(
        r"^(?:fix|perf|refactor|docs|test|build|ci|chore|style)(?:\([^)\n]+\))?!?:",
        first,
        re.IGNORECASE,
    ):
        return "patch"
    if text:
        return "patch"
    return "none"


def classify_range(tag, revision="HEAD"):
    log = command(["git", "log", "--format=%B%x1e", f"{tag}..{revision}"])
    bumps = [classify_commit(message) for message in log.split("\x1e") if message.strip()]
    if "major" in bumps:
        return "major"
    if "minor" in bumps:
        return "minor"
    if "patch" in bumps:
        return "patch"
    return "none"


def next_version(current, bump):
    major, minor, patch = parse_version(current)
    if bump == "major":
        return f"{major + 1}.0.0"
    if bump == "minor":
        return f"{major}.{minor + 1}.0"
    if bump == "patch":
        return f"{major}.{minor}.{patch + 1}"
    return f"{major}.{minor}.{patch}"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--revision", default="HEAD")
    args = parser.parse_args()
    try:
        tag = latest_stable_tag(args.revision)
        bump = classify_range(tag, args.revision)
        current = tag.removeprefix("v")
        print(f"latest={tag}")
        print(f"bump={bump}")
        print(f"next={next_version(current, bump)}")
        return 0
    except ReleaseVersionError as error:
        print(f"error: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())

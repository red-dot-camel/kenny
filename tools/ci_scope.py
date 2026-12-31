"""Select PR validation from the exact merge result, not a paginated PR file list."""

import os
import re
import subprocess
import sys


def file_scope(path):
    if path in {"README.md", "AGENTS.md", "LICENSE"} or re.fullmatch(
        r"(docs/.+|\.github/(copilot-instructions|(?:instructions|agents)/[^/]+))\.md", path
    ) or re.fullmatch(r"docs/assets/.+\.(png|svg|webp)", path) or path.startswith("site/"):
        return "docs"  # the static product page is not part of the image
    if path in {
        "src/Kenny.Web/DateDisplay.cs",
        "src/Kenny.Web/Components/Pages/Settings/AboutPage.razor",
        "tests/Kenny.Tests/Web/DateDisplayTests.cs",
        "tests/Kenny.Tests/Web/AboutTests.cs",
    }:
        return "display"
    if re.fullmatch(r"src/Kenny\.Core/Help/Content/(de|en)/[^/]+\.md", path) or path in {
        "tests/Kenny.Tests/Help/HelpCatalogTests.cs", "tests/Kenny.Tests/Web/HelpTests.cs",
    }:
        return "help"
    if path in {
        "src/Kenny.Web/Resources/Messages.resx", "src/Kenny.Web/Resources/Messages.de.resx",
        "tests/Kenny.Tests/Web/LocalizationTests.cs",
    }:
        return "ui-copy"
    # Known application logic needs all integration tests, but not a new runtime image.
    # Keep schema, shared configuration, external tool and packaging changes out of this list.
    if re.fullmatch(
        r"src/Kenny\.Core/(Access|Ai|Archive|Backup|Documents|Escl|Jobs|Maintenance|Paperless|Research|Rules|Tags|Transfer)/[^/]+\.cs"
        r"|src/Kenny\.Web/Components/.+\.(cs|razor)|tests/Kenny\.Tests/.+\.cs", path
    ):
        return "solution"
    return "full"


def classify(paths):
    scopes = {file_scope(path) for path in paths}
    if not scopes or "full" in scopes:
        return "full"
    scopes.discard("docs")
    if "solution" in scopes:
        return "solution"
    if len(scopes) > 1:
        return "ui-copy"  # union of the three bounded presentation groups
    return scopes.pop() if scopes else "docs"


TEST_NAMESPACES = {
    "Access", "Ai", "Archive", "Backup", "Escl", "Jobs", "Maintenance", "Paperless", "Research", "Rules", "Tags", "Transfer",
}


def namespaces(paths):
    """Test namespaces covering a 'solution' change, or None when only the whole suite is safe.

    The merge to dev runs the whole suite, so a pull request only needs the areas it touched.
    """
    found = set()
    for path in paths:
        match = re.fullmatch(r"src/Kenny\.Core/([^/]+)/[^/]+\.cs", path)
        if match and match[1] in TEST_NAMESPACES:
            found.add(match[1])
        elif path.startswith("src/Kenny.Web/Components/"):
            found.add("Web")
        elif match := re.fullmatch(r"tests/Kenny\.Tests/([^/]+)/.+\.cs", path):
            if match[1] in TEST_NAMESPACES | {"Web", "Data"}:
                found.add(match[1])
            else:
                return None
        elif (scope := file_scope(path)) == "solution":
            return None  # a test helper or an area without its own test namespace
        elif scope in {"display", "ui-copy"}:
            found.add("Web")
        elif scope == "help":
            found.update({"Help", "Web"})
    return sorted(found) or None


def changed_paths():
    # Include both sides of renames, deletions and odd filenames without shell parsing.
    diff = subprocess.run(
        ["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD", "--"],
        stdout=subprocess.PIPE, check=False,
    )
    if diff.returncode:
        print("Cannot read the base-to-merge diff; requiring full validation.", file=sys.stderr)
        return None
    return [os.fsdecode(path) for path in diff.stdout.split(b"\0") if path]


def merge_scope():
    paths = changed_paths()
    return "full" if paths is None else classify(paths)


if __name__ == "__main__":
    if sys.argv[1:] == ["--namespaces"]:
        paths = changed_paths()
        print(" ".join(f"Kenny.Tests.{name}*" for name in (namespaces(paths) or [])) if paths else "")
    else:
        print(merge_scope())

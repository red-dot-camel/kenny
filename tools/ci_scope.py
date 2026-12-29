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


def merge_scope():
    # Include both sides of renames, deletions and odd filenames without shell parsing.
    diff = subprocess.run(
        ["git", "diff", "--no-renames", "--name-only", "-z", "HEAD^1", "HEAD", "--"],
        stdout=subprocess.PIPE, check=False,
    )
    if diff.returncode:
        print("Cannot read the base-to-merge diff; requiring full validation.", file=sys.stderr)
        return "full"
    return classify(os.fsdecode(path) for path in diff.stdout.split(b"\0") if path)


if __name__ == "__main__":
    print(merge_scope())

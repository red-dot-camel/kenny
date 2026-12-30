#!/usr/bin/env python3
"""Extracts page text from the synthetic sample PDFs: the text layer when present, Tesseract otherwise.

Usage: extract_text.py <samples-folder> <tesseract-language> <output.json> <relative-pdf>...
The output maps each relative PDF path to a list of {"engine", "text"} pages.
"""
import json
import os
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

MIN_LAYER = 20
ROTATE_BELOW = 70.0
# Tesseract's own threads fight with the worker pool and make a run far slower.
os.environ["OMP_THREAD_LIMIT"] = "1"


def pages(pdf: Path) -> int:
    info = subprocess.run(["pdfinfo", str(pdf)], capture_output=True, text=True, check=True).stdout
    return int(next(line.split()[1] for line in info.splitlines() if line.startswith("Pages:")))


def recognise(image: Path, language: str) -> tuple[str, float]:
    """Returns the text and the mean word confidence."""
    tsv = subprocess.run(["tesseract", str(image), "-", "-l", language, "tsv"],
                         capture_output=True, text=True, check=True).stdout
    confidences = []
    for line in tsv.splitlines()[1:]:
        cells = line.split("\t")
        if len(cells) == 12 and cells[0] == "5" and cells[11].strip():
            confidences.append(float(cells[10]))
    text = subprocess.run(["tesseract", str(image), "-", "-l", language],
                          capture_output=True, text=True, check=True).stdout.strip()
    return text, sum(confidences) / len(confidences) if confidences else 0.0


def ocr(image: Path, language: str) -> str:
    """Reads a page, trying it turned upside down when the first read is poor."""
    text, confidence = recognise(image, language)
    if confidence >= ROTATE_BELOW:
        return text
    flipped = image.with_name("flipped.png")
    subprocess.run(["convert", str(image), "-rotate", "180", str(flipped)], check=True)
    other, other_confidence = recognise(flipped, language)
    return other if other_confidence > confidence else text


def extract(root: Path, language: str, relative: str) -> list[dict]:
    pdf = root / relative
    result = []
    for number in range(1, pages(pdf) + 1):
        layer = subprocess.run(
            ["pdftotext", "-layout", "-f", str(number), "-l", str(number), str(pdf), "-"],
            capture_output=True, text=True, check=True).stdout.strip()
        if len(layer) >= MIN_LAYER:
            result.append({"engine": "Embedded", "text": layer})
            continue
        with tempfile.TemporaryDirectory() as work:
            base = Path(work) / "page"
            subprocess.run(["pdftoppm", "-r", "200", "-png", "-f", str(number), "-l", str(number),
                            "-singlefile", str(pdf), str(base)], check=True)
            text = ocr(Path(f"{base}.png"), language)
        result.append({"engine": "Tesseract", "text": text})
    return result


def main() -> None:
    root, language, output, *files = sys.argv[1:]
    with ThreadPoolExecutor(max_workers=4) as pool:
        texts = dict(zip(files, pool.map(lambda f: extract(Path(root), language, f), files)))
    Path(output).write_text(json.dumps(texts, ensure_ascii=False, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main()

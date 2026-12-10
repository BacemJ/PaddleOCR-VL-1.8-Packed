"""Utilities for sanitizing PaddleOCR-VL Markdown output to text and tables only."""

from __future__ import annotations

import re
from pathlib import Path

_MD_IMAGE_RE = re.compile(r"!\[[^\]]*\]\([^)]*\)")
_HTML_IMG_RE = re.compile(r"<img\b[^>]*>", re.IGNORECASE)
_EMPTY_DIV_RE = re.compile(r"<div\b[^>]*>\s*</div>", re.IGNORECASE)
_MULTI_BLANK_RE = re.compile(r"\n{3,}")


def sanitize_markdown_text_and_tables(markdown: str) -> str:
    """Remove image references and normalize whitespace while preserving text and tables."""
    if not markdown:
        return ""

    cleaned = markdown.replace("\r\n", "\n").replace("\r", "\n")
    cleaned = _MD_IMAGE_RE.sub("", cleaned)
    cleaned = _HTML_IMG_RE.sub("", cleaned)
    cleaned = _EMPTY_DIV_RE.sub("", cleaned)

    lines = [line.rstrip() for line in cleaned.split("\n")]
    cleaned = "\n".join(lines)
    cleaned = _MULTI_BLANK_RE.sub("\n\n", cleaned).strip()
    return f"{cleaned}\n" if cleaned else ""


def resolve_output_path(target_path: Path, collision_policy: str) -> Path | None:
    """Resolve output .md path according to collision policy ('skip', 'overwrite', 'rename').

    Returns None when policy is 'skip' and target_path already exists.
    """
    policy = (collision_policy or "skip").strip().lower()
    if not target_path.exists():
        return target_path

    if policy == "overwrite":
        return target_path
    if policy == "skip":
        return None
    if policy == "rename":
        stem = target_path.stem
        suffix = target_path.suffix
        parent = target_path.parent
        counter = 1
        while True:
            candidate = parent / f"{stem} ({counter}){suffix}"
            if not candidate.exists():
                return candidate
            counter += 1

    return None

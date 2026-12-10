import sys
import tempfile
import unittest
from pathlib import Path

WORKER_DIR = Path(__file__).resolve().parents[2] / "src" / "Worker"
sys.path.insert(0, str(WORKER_DIR))

from markdown_sanitizer import resolve_output_path, sanitize_markdown_text_and_tables


class MarkdownSanitizerTests(unittest.TestCase):
    def test_strips_markdown_and_html_images_while_keeping_tables_and_text(self) -> None:
        raw = (
            "# Annual Report\n\n"
            "Summary paragraph.\n\n"
            "![](imgs/chart_01.jpg)\n\n"
            '<div align="center"><img src="imgs/fig2.png" width="400"/></div>\n\n'
            "| Item | Amount |\n"
            "| --- | --- |\n"
            "| Revenue | $1200 |\n\n\n\n"
            "End of page.\n"
        )
        cleaned = sanitize_markdown_text_and_tables(raw)
        self.assertNotIn("imgs/chart_01.jpg", cleaned)
        self.assertNotIn("<img", cleaned)
        self.assertNotIn("<div", cleaned)
        self.assertIn("# Annual Report", cleaned)
        self.assertIn("| Revenue | $1200 |", cleaned)
        self.assertNotIn("\n\n\n", cleaned)
        self.assertTrue(cleaned.endswith("\n"))

    def test_collision_policies(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            existing = root / "doc.md"
            existing.write_text("old", encoding="utf-8")

            self.assertIsNone(resolve_output_path(existing, "skip"))
            self.assertEqual(resolve_output_path(existing, "overwrite"), existing)
            self.assertEqual(resolve_output_path(existing, "rename"), root / "doc (1).md")

            (root / "doc (1).md").write_text("old1", encoding="utf-8")
            self.assertEqual(resolve_output_path(existing, "rename"), root / "doc (2).md")


if __name__ == "__main__":
    unittest.main()

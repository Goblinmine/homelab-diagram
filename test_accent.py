"""[INPUT]: build.py 的 accent 函数源码。
[OUTPUT]: 十六进制颜色及深浅主题的回归验证。
[POS]: 隔离颜色函数，测试时不读取清单或执行绘图。
[PROTOCOL]: Update this header on change, then check AGENTS.md
"""
import ast
from pathlib import Path
import re
import unittest


class AccentTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        source = ast.parse(Path(__file__).with_name("build.py").read_text())
        function = next(node for node in source.body
                        if isinstance(node, ast.FunctionDef) and node.name == "accent")
        cls.namespace = {"MODE": "light", "re": re}
        exec(compile(ast.Module(body=[function], type_ignores=[]), "build.py", "exec"), cls.namespace)

    def setUp(self):
        self.namespace["MODE"] = "light"

    def test_short_hex_matches_expanded_color(self):
        for short, full in (("#abc", "#aabbcc"), ("#AbC", "#AAbbCC"),
                            ("#fff", "#ffffff"), ("#000", "#000000"),
                            ("#f00", "#ff0000")):
            with self.subTest(color=short):
                self.assertEqual(self.namespace["accent"](short), self.namespace["accent"](full))

    def test_long_hex_keeps_existing_behavior(self):
        self.assertEqual(self.namespace["accent"]("#123456"), "#123456")
        self.assertEqual(self.namespace["accent"]("#000000"), "#000000")

    def test_dark_mode_leaves_colors_unchanged(self):
        self.namespace["MODE"] = "dark"
        for color in ("#abc", "#AbC", "#58a6ff", "#ffffff"):
            self.assertEqual(self.namespace["accent"](color), color)

    def test_invalid_light_colors_have_actionable_error(self):
        for color in ("abc", "#ab", "#abcd", "#12345678", "#ggg", "red"):
            with self.subTest(color=color), self.assertRaisesRegex(SystemExit, "expected #RGB or #RRGGBB"):
                self.namespace["accent"](color)


if __name__ == "__main__":
    unittest.main()

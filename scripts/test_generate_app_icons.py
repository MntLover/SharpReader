#!/usr/bin/env python3
"""Regression checks for the canonical vector book icon and all platform exports.

Requires Pillow. Run: python3 scripts/test_generate_app_icons.py
"""
import contextlib
from io import StringIO
import json
import math
from pathlib import Path
import runpy
import tempfile
import unittest
import xml.etree.ElementTree as ET

from PIL import Image

API = runpy.run_path(str(Path(__file__).with_name("generate_app_icons.py")))
ROOT = API["ROOT"]
MARK = next(template for template in API["TEMPLATES"] if template.path.endswith("Mark.png"))
IOS = next(template for template in API["TEMPLATES"] if template.path.endswith("AppIcon.png"))
TOUCH = next(template for template in API["TEMPLATES"] if template.path.endswith("apple-touch-icon.png"))
TRAY = next(template for template in API["TEMPLATES"] if template.kind == "stencil")
ANDROID_FG = next(
    template for template in API["TEMPLATES"] if template.path.endswith("app_icon_foreground.png")
)


def stroke_samples(scale: float = 1.0) -> list[tuple[float, float]]:
    """Points that lie squarely on the centerlines of all five strokes."""
    points = (
        (API["X_LEFT"], (API["Y_TOP"] + API["Y_TOP_EDGE"]) / 2),
        (API["X_RIGHT"], (API["Y_TOP"] + API["Y_TOP_EDGE"]) / 2),
        ((API["X_RIGHT"] + API["TR_TIP"][0]) / 2, API["Y_TOP_EDGE"]),
        ((API["P1_END"][0] + 620.0) / 2, API["Y_PAGE_1"]),
        ((API["P2_END"][0] + 620.0) / 2, API["Y_PAGE_2"]),
        ((API["X_LEFT"] + API["R_BL"] + 620.0) / 2, API["Y_BOTTOM"]),
    )
    return [API["scale_point"](point, scale) for point in points]


def white_samples(scale: float = 1.0) -> list[tuple[float, float]]:
    """Interior plate points that must remain pure background."""
    points = (
        (330.0, 440.0),
        (640.0, 610.0),
        (600.0, 420.0),
        (200.0, 200.0),
    )
    return [API["scale_point"](point, scale) for point in points]


def pixel_at(image: Image.Image, point: tuple[float, float]):
    return image.getpixel(tuple(round(value * image.width / API["CANVAS"]) for value in point))


class AppIconGenerationTests(unittest.TestCase):
    def test_vector_geometry_invariants(self):
        strokes = API["build_strokes"](scale=1.0)
        self.assertEqual(len(strokes), 5)
        # Vertical spine bands share top cap height and stay cleanly separated.
        self.assertEqual(strokes[0].polyline[0][1], strokes[1].polyline[0][1])
        self.assertGreater(API["X_RIGHT"] - API["X_LEFT"], 120.0)
        # Right perspective diagonals stay parallel.
        slopes = []
        for tip, vertex in (
            (API["TR_TIP"], API["V1"]),
            (API["MR_TIP"], API["V2"]),
            (API["BR_TIP"], API["V3"]),
        ):
            dx = tip[0] - vertex[0]
            dy = tip[1] - vertex[1]
            slopes.append(dx / dy)
        for slope in slopes[1:]:
            self.assertLess(abs(slope - slopes[0]), 0.03)
        # White rounded-square corner radius matches the reference ratio (~0.26).
        ratio = API["PLATE_RADIUS"] / API["PLATE_SIZE"]
        self.assertAlmostEqual(ratio, 0.2595, places=3)

    def test_svg_source_is_valid_with_rounded_plate_and_five_round_paths(self):
        svg_text = API["svg_document"]()
        root = ET.fromstring(svg_text)
        ns = "{http://www.w3.org/2000/svg}"
        self.assertEqual(root.tag, f"{ns}svg")
        self.assertEqual(root.attrib["viewBox"], "0 0 1024 1024")
        rect = root.find(f"{ns}rect")
        self.assertIsNotNone(rect)
        self.assertEqual(rect.attrib["fill"], API["PLATE_HEX"])
        group = root.find(f"{ns}g")
        self.assertIsNotNone(group)
        self.assertEqual(group.attrib["stroke"], API["INK_HEX"])
        self.assertEqual(group.attrib["stroke-linecap"], "round")
        self.assertEqual(group.attrib["stroke-linejoin"], "round")
        paths = group.findall(f"{ns}path")
        self.assertEqual(len(paths), 5)

    def test_flat_desktop_icon_has_white_rounded_plate_and_ink_strokes(self):
        desktop = API["render_icon"](API["IconTemplate"]("test", 1024))
        self.assertEqual((desktop.size, desktop.mode), ((1024, 1024), "RGBA"))
        for corner in ((38, 38), (986, 38), (986, 986), (38, 986)):
            self.assertEqual(desktop.getpixel(corner)[3], 0)
        for point in white_samples():
            self.assertEqual(pixel_at(desktop, point), (*API["PLATE_RGB"], 255))
        for point in stroke_samples():
            self.assertEqual(pixel_at(desktop, point), (*API["INK"], 255))

    def test_mark_layer_has_constant_ink_rgb_and_no_halos(self):
        mark = API["render_icon"](MARK)
        self.assertEqual((mark.size, mark.mode), ((1024, 1024), "RGBA"))
        for point in white_samples(API["FULLBLEED_SCALE"]):
            self.assertEqual(pixel_at(mark, point), (0, 0, 0, 0))
        for point in stroke_samples(API["FULLBLEED_SCALE"]):
            self.assertEqual(pixel_at(mark, point), (*API["INK"], 255))
        non_empty = [pixel[:3] for pixel in mark.getdata() if pixel[3] > 0]
        self.assertTrue(non_empty)
        self.assertTrue(all(rgb == API["INK"] for rgb in non_empty))

    def test_ios_and_touch_icons_are_opaque_rgb_on_pure_white(self):
        for template, expected_size in ((IOS, (1024, 1024)), (TOUCH, (180, 180))):
            with self.subTest(path=template.path):
                image = API["render_icon"](template)
                self.assertEqual((image.size, image.mode), (expected_size, "RGB"))
                for corner in ((0, 0), (expected_size[0] - 1, 0), (0, expected_size[1] - 1)):
                    self.assertEqual(image.getpixel(corner), API["PLATE_RGB"])
                for point in stroke_samples(API["FULLBLEED_SCALE"]):
                    actual = pixel_at(image, point)
                    if expected_size == (1024, 1024):
                        self.assertEqual(actual, API["INK"])
                    else:
                        self.assertTrue(
                            all(abs(a - b) <= 8 for a, b in zip(actual, API["INK"])),
                            f"Expected near {API['INK']}, got {actual}",
                        )

    def test_tray_is_a_black_template_fitting_inside_macos_crop(self):
        result = API["render_icon"](TRAY)
        self.assertEqual((result.size, result.mode), ((128, 128), "RGBA"))
        self.assertTrue(all(pixel[:3] == (0, 0, 0) for pixel in result.getdata()))
        bbox = result.getchannel("A").getbbox()
        self.assertIsNotNone(bbox)
        # MainWindow.Tray.cs crops [14, 114] out of 128x128 for the menu bar.
        self.assertGreaterEqual(bbox[0], 16)
        self.assertGreaterEqual(bbox[1], 16)
        self.assertLessEqual(bbox[2], 112)
        self.assertLessEqual(bbox[3], 112)
        for point in stroke_samples(API["FULLBLEED_SCALE"]):
            self.assertGreater(pixel_at(result, point)[3], 235)

    def test_android_foreground_fits_within_adaptive_safe_zone(self):
        fg = API["render_icon"](ANDROID_FG)
        self.assertEqual((fg.size, fg.mode), ((432, 432), "RGBA"))
        alpha = fg.getchannel("A")
        bbox = alpha.getbbox()
        self.assertIsNotNone(bbox)
        cx = cy = fg.width / 2.0
        safe_radius = 33.0 / 108.0 * fg.width
        max_dist = max(
            math.hypot(x - cx, y - cy)
            for y in range(bbox[1], bbox[3])
            for x in range(bbox[0], bbox[2])
            if alpha.getpixel((x, y)) > 16
        )
        self.assertLess(max_dist, safe_radius - 8.0)
        colors_xml = (ROOT / "src/Libzora.Mobile.Android/Resources/values/colors.xml").read_text(encoding="utf-8")
        self.assertIn("#FFFFFFFF", colors_xml)

    def test_platform_padding_and_sizes_are_preserved(self):
        for template in API["TEMPLATES"]:
            with self.subTest(path=template.path):
                result = API["render_icon"](template)
                self.assertEqual(result.size, (template.size, template.size))
                self.assertEqual(result.mode, "RGB" if template.opaque else "RGBA")
                if template.scale != 1.0:
                    bounds = result.getchannel("A").getbbox()
                    self.assertGreater(bounds[0], 0)
                    self.assertLess(bounds[2], template.size)

    def test_composer_layers_use_white_fill_and_single_mark(self):
        config = json.loads((ROOT / API["COMPOSER_CONFIG"]).read_text(encoding="utf-8"))
        layers = config["groups"][0]["layers"]
        self.assertEqual([layer["image-name"] for layer in layers], ["Mark.png"])
        self.assertEqual(layers[0]["position"]["scale"], 1)
        self.assertEqual(layers[0]["position"]["translation-in-points"], [0, 0])
        rgba = [float(value) for value in config["fill"]["solid"].removeprefix("srgb:").split(",")]
        self.assertEqual(rgba, [1.0, 1.0, 1.0, 1.0])
        assets_dir = ROOT / "scripts/macos/Libzora.icon/Assets"
        self.assertFalse((assets_dir / "Page.png").exists())
        self.assertFalse((assets_dir / "Spine.png").exists())

    def test_ico_exports_keep_every_existing_frame(self):
        for path, _, sizes in API["ICO_VARIANTS"]:
            with self.subTest(path=path), Image.open(ROOT / path) as icon:
                self.assertEqual(icon.ico.sizes(), {(size, size) for size in sizes})

    def test_generation_is_template_free_and_byte_deterministic(self):
        with tempfile.TemporaryDirectory(prefix="libzora-icon-test-") as directory, contextlib.redirect_stdout(StringIO()):
            root = Path(directory)
            API["generate"](root)
            before = {str(path.relative_to(root)): path.read_bytes() for path in root.rglob("*") if path.is_file()}
            API["generate"](root)
            after = {str(path.relative_to(root)): path.read_bytes() for path in root.rglob("*") if path.is_file()}
            self.assertEqual(before, after)
            self.assertEqual(API["generate"](root, check=True), [])
            target = root / API["DESKTOP_ICON"]
            with Image.open(target) as icon:
                changed = icon.copy()
            changed.putpixel((128, 128), (255, 0, 0, 255))
            changed.save(target)
            self.assertEqual(API["generate"](root, check=True), [API["DESKTOP_ICON"]])

    def test_checker_reports_missing_exports(self):
        with tempfile.TemporaryDirectory(prefix="libzora-icon-test-") as directory:
            missing = API["generate"](Path(directory), check=True)
            expected = (
                {template.path for template in API["TEMPLATES"]}
                | {path for path, _, _ in API["ICO_VARIANTS"]}
                | {API["SVG_SOURCE"], API["COMPOSER_CONFIG"]}
            )
            self.assertEqual(set(missing), expected)

    def test_checker_reports_composer_settings_drift(self):
        with tempfile.TemporaryDirectory(prefix="libzora-icon-config-test-") as directory, contextlib.redirect_stdout(StringIO()):
            root = Path(directory)
            API["generate"](root)
            path = root / API["COMPOSER_CONFIG"]
            config = json.loads(path.read_text(encoding="utf-8"))
            config["groups"][0]["layers"][0]["position"]["scale"] = 1.2
            path.write_text(json.dumps(config), encoding="utf-8")
            self.assertEqual(API["generate"](root, check=True), [API["COMPOSER_CONFIG"]])
            path.write_text("invalid json", encoding="utf-8")
            self.assertEqual(API["generate"](root, check=True), [API["COMPOSER_CONFIG"]])

    def test_all_checked_in_exports_match_the_generator(self):
        self.assertEqual(API["generate"](ROOT, check=True), [])


if __name__ == "__main__":
    unittest.main()

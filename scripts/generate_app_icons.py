#!/usr/bin/env python3
"""Generate Libzora's vector book-linework icon and all platform exports.

One canonical vector geometry model drives both the master SVG source
(``scripts/icons/libzora.svg``) and every supersampled PNG/ICO/Icon Composer
export so proportions, corner radii, round caps, and spacing match across
Desktop, iOS, Android, and Website.

Requires Pillow 11.3.0 for reproducible raster output.
Install: python3 -m pip install Pillow==11.3.0
Run: python3 scripts/generate_app_icons.py
Check: python3 scripts/generate_app_icons.py --check
Preview elsewhere: python3 scripts/generate_app_icons.py --output /tmp/icons
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass
from functools import lru_cache
from io import BytesIO
import json
import math
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
CANVAS = 1024
SUPERSAMPLE = 4
Point = tuple[float, float]

# Rounded-square white plate bounds inside the 1024x1024 desktop canvas.
PLATE_ORIGIN = 38.0
PLATE_SIZE = 948.0
PLATE_RADIUS = 246.0
FULLBLEED_SCALE = CANVAS / PLATE_SIZE

# Neutral dark ink and pure white plate matching the reference artwork.
INK = (28, 25, 25)
INK_HEX = "#1C1919"
PLATE_RGB = (255, 255, 255)
PLATE_HEX = "#FFFFFF"

# Canonical glyph geometry in 1024x1024 desktop canvas coordinates.
X_LEFT = 254.2
X_RIGHT = 405.7
Y_TOP = 270.3
Y_TOP_EDGE = 555.4
Y_PAGE_1 = 666.3
Y_PAGE_2 = 717.4
Y_BOTTOM = 772.9

TR_TIP: Point = (786.0, Y_TOP_EDGE)
MR_TIP: Point = (784.2, 618.9)
BR_TIP: Point = (783.8, 677.5)

V1: Point = (683.7, Y_PAGE_1)
V2: Point = (691.0, Y_PAGE_2)
V3: Point = (694.3, Y_BOTTOM)

P1_END: Point = (378.4, Y_PAGE_1)
P2_END: Point = (336.6, Y_PAGE_2)

R_BL = 42.7
R_B1 = 68.2
R_B2 = 77.3
R_B3 = 73.9

# Optical stroke weights in 1024x1024 desktop canvas coordinates: outer cover
# and spines sit slightly fuller while stacked inner page lines stay crisp and open.
W_OUTER = 27.6
W_INNER = 23.4


@dataclass(frozen=True)
class FilletGeometry:
    tangent1: Point
    tangent2: Point
    center: Point
    radius: float
    start_angle: float
    sweep_angle: float
    sweep_flag: int


def compute_fillet(p0: Point, vertex: Point, p2: Point, radius: float) -> FilletGeometry:
    """Compute exact circular arc tangent points and sweep for corner p0 -> vertex -> p2."""
    ux1, uy1 = p0[0] - vertex[0], p0[1] - vertex[1]
    ux2, uy2 = p2[0] - vertex[0], p2[1] - vertex[1]
    len1 = math.hypot(ux1, uy1)
    len2 = math.hypot(ux2, uy2)
    u1 = (ux1 / len1, uy1 / len1)
    u2 = (ux2 / len2, uy2 / len2)
    dot = max(-1.0, min(1.0, u1[0] * u2[0] + u1[1] * u2[1]))
    half_angle = math.acos(dot) / 2.0
    t_dist = radius / math.tan(half_angle)
    c_dist = radius / math.sin(half_angle)
    bx, by = u1[0] + u2[0], u1[1] + u2[1]
    b_len = math.hypot(bx, by)
    center = (vertex[0] + bx / b_len * c_dist, vertex[1] + by / b_len * c_dist)
    t1 = (vertex[0] + u1[0] * t_dist, vertex[1] + u1[1] * t_dist)
    t2 = (vertex[0] + u2[0] * t_dist, vertex[1] + u2[1] * t_dist)
    a1 = math.atan2(t1[1] - center[1], t1[0] - center[0])
    a2 = math.atan2(t2[1] - center[1], t2[0] - center[0])
    da = (a2 - a1 + math.pi) % (2.0 * math.pi) - math.pi
    d1 = (t1[0] - center[0], t1[1] - center[1])
    d2 = (t2[0] - center[0], t2[1] - center[1])
    sweep_flag = 1 if (d1[0] * d2[1] - d1[1] * d2[0]) > 0 else 0
    return FilletGeometry(t1, t2, center, radius, a1, da, sweep_flag)


def sample_fillet(fillet: FilletGeometry, steps: int = 64) -> list[Point]:
    """Sample points along a circular fillet arc."""
    cx, cy = fillet.center
    r = fillet.radius
    return [
        (
            cx + r * math.cos(fillet.start_angle + fillet.sweep_angle * i / steps),
            cy + r * math.sin(fillet.start_angle + fillet.sweep_angle * i / steps),
        )
        for i in range(steps + 1)
    ]


def scale_point(point: Point, scale: float, center: float = CANVAS / 2.0) -> Point:
    return (
        center + (point[0] - center) * scale,
        center + (point[1] - center) * scale,
    )


@dataclass(frozen=True)
class VectorStroke:
    polyline: tuple[Point, ...]
    svg_d: str
    width: float


def build_strokes(scale: float = 1.0) -> tuple[VectorStroke, ...]:
    """Build all 5 round-capped strokes as both sampled polylines and SVG paths."""
    def pt(p: Point) -> Point:
        return scale_point(p, scale)

    def fmt(p: Point) -> str:
        return f"{p[0]:.2f},{p[1]:.2f}"

    def arc_svg(fillet: FilletGeometry) -> str:
        return f"A {fillet.radius:.2f},{fillet.radius:.2f} 0 0 {fillet.sweep_flag} {fmt(fillet.tangent2)}"

    x_left = pt((X_LEFT, 0))[0]
    x_right = pt((X_RIGHT, 0))[0]
    y_top = pt((0, Y_TOP))[1]
    y_j = pt((0, Y_TOP_EDGE))[1]
    y_p1 = pt((0, Y_PAGE_1))[1]
    y_p2 = pt((0, Y_PAGE_2))[1]
    y_bot = pt((0, Y_BOTTOM))[1]
    tr = pt(TR_TIP)
    mr = pt(MR_TIP)
    br = pt(BR_TIP)
    v1 = pt(V1)
    v2 = pt(V2)
    v3 = pt(V3)
    p1_end = pt(P1_END)
    p2_end = pt(P2_END)
    r_bl = R_BL * scale
    r_b1 = R_B1 * scale
    r_b2 = R_B2 * scale
    r_b3 = R_B3 * scale
    w_outer = W_OUTER * scale
    w_inner = W_INNER * scale

    # 1. Outer cover: left vertical band -> bottom-left bend -> bottom spine -> right bend -> bottom-right edge
    bl_fillet = compute_fillet((x_left, y_top), (x_left, y_bot), v3, r_bl)
    br_fillet = compute_fillet((x_left, y_bot), v3, br, r_b3)
    s1_pts = (
        (x_left, y_top),
        *sample_fillet(bl_fillet),
        *sample_fillet(br_fillet),
        br,
    )
    s1_svg = (
        f"M {fmt((x_left, y_top))} "
        f"L {fmt(bl_fillet.tangent1)} {arc_svg(bl_fillet)} "
        f"L {fmt(br_fillet.tangent1)} {arc_svg(br_fillet)} "
        f"L {fmt(br)}"
    )

    # 2. Inner bookmark band -> fold junction -> diagonal crease into bottom-left tangent
    crease_end = (x_left, y_bot - r_bl)
    crease_top = (x_right, y_j + 2.0 * scale)
    s2_pts = ((x_right, y_top), crease_top, crease_end)
    s2_svg = f"M {fmt((x_right, y_top))} L {fmt(crease_top)} L {fmt(crease_end)}"

    # 3. Top cover horizontal edge
    s3_pts = ((x_right, y_j), tr)
    s3_svg = f"M {fmt((x_right, y_j))} L {fmt(tr)}"

    # 4. Top stacked page fold
    b1_fillet = compute_fillet(tr, v1, p1_end, r_b1)
    s4_pts = (tr, *sample_fillet(b1_fillet), p1_end)
    s4_svg = f"M {fmt(tr)} L {fmt(b1_fillet.tangent1)} {arc_svg(b1_fillet)} L {fmt(p1_end)}"

    # 5. Middle stacked page fold
    b2_fillet = compute_fillet(mr, v2, p2_end, r_b2)
    s5_pts = (mr, *sample_fillet(b2_fillet), p2_end)
    s5_svg = f"M {fmt(mr)} L {fmt(b2_fillet.tangent1)} {arc_svg(b2_fillet)} L {fmt(p2_end)}"

    return (
        VectorStroke(s1_pts, s1_svg, w_outer),
        VectorStroke(s2_pts, s2_svg, w_outer),
        VectorStroke(s3_pts, s3_svg, w_outer),
        VectorStroke(s4_pts, s4_svg, w_inner),
        VectorStroke(s5_pts, s5_svg, w_inner),
    )


def svg_document() -> str:
    """Return the canonical 1024x1024 SVG source document."""
    strokes = build_strokes(scale=1.0)
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {CANVAS} {CANVAS}" width="{CANVAS}" height="{CANVAS}">',
        f'  <rect x="{PLATE_ORIGIN:.0f}" y="{PLATE_ORIGIN:.0f}" '
        f'width="{PLATE_SIZE:.0f}" height="{PLATE_SIZE:.0f}" '
        f'rx="{PLATE_RADIUS:.0f}" ry="{PLATE_RADIUS:.0f}" '
        f'fill="{PLATE_HEX}" stroke="#000000" stroke-opacity="0.06" stroke-width="2" />',
        f'  <g fill="none" stroke="{INK_HEX}" stroke-linecap="round" stroke-linejoin="round">',
    ]
    for stroke in strokes:
        lines.append(f'    <path d="{stroke.svg_d}" stroke-width="{stroke.width:.2f}" />')
    lines.extend(("  </g>", "</svg>", ""))
    return "\n".join(lines)


def rasterize_strokes(strokes: tuple[VectorStroke, ...], size: int) -> Image.Image:
    """Rasterize round-capped strokes cleanly into an L-mode alpha mask at `size`."""
    mask = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(mask)
    scale = size / CANVAS
    for stroke in strokes:
        radius = stroke.width * scale / 2.0
        scaled_pts = [(x * scale, y * scale) for x, y in stroke.polyline]
        for (x0, y0), (x1, y1) in zip(scaled_pts, scaled_pts[1:]):
            dx, dy = x1 - x0, y1 - y0
            length = math.hypot(dx, dy)
            if length > 1e-6:
                nx, ny = -dy / length * radius, dx / length * radius
                draw.polygon(
                    [(x0 + nx, y0 + ny), (x1 + nx, y1 + ny), (x1 - nx, y1 - ny), (x0 - nx, y0 - ny)],
                    fill=255,
                )
        for x, y in scaled_pts:
            draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=255)
    return mask


def mask_to_colored_rgba(mask: Image.Image, rgb: tuple[int, int, int]) -> Image.Image:
    """Apply `rgb` only where `mask` > 0 and keep zero RGB where fully transparent."""
    image = Image.new("RGBA", mask.size, (*rgb, 255))
    image.putalpha(mask)
    image.paste((0, 0, 0, 0), (0, 0, mask.width, mask.height), mask.point(lambda v: 255 if v == 0 else 0))
    return image


@lru_cache(maxsize=1)
def masters() -> dict[str, Image.Image]:
    """Rasterize shared 4x masters once; resize/pad these for each platform."""
    size = CANVAS * SUPERSAMPLE

    plate_mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(plate_mask).rounded_rectangle(
        (
            PLATE_ORIGIN * SUPERSAMPLE,
            PLATE_ORIGIN * SUPERSAMPLE,
            (PLATE_ORIGIN + PLATE_SIZE) * SUPERSAMPLE - 1,
            (PLATE_ORIGIN + PLATE_SIZE) * SUPERSAMPLE - 1,
        ),
        radius=PLATE_RADIUS * SUPERSAMPLE,
        fill=255,
    )
    plate = Image.new("RGBA", (size, size), (*PLATE_RGB, 255))
    plate.putalpha(plate_mask)

    # Whisper-subtle inset rim strictly inside the plate perimeter so the white
    # icon stays crisp on light surfaces without bleeding into transparent margins.
    rim_alpha = ImageChops.subtract(
        plate_mask,
        plate_mask.filter(ImageFilter.GaussianBlur(3.5 * SUPERSAMPLE)),
    )
    rim_alpha = ImageChops.multiply(rim_alpha, plate_mask).point(lambda v: min(255, round(v * 0.22)))
    rim = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    rim.putalpha(rim_alpha)
    plate = Image.alpha_composite(plate, rim)

    desktop_mask = rasterize_strokes(build_strokes(scale=1.0), size)
    desktop_ink = Image.new("RGBA", (size, size), (*INK, 0))
    desktop_ink.putalpha(desktop_mask)
    flat = Image.alpha_composite(plate, desktop_ink)

    fullbleed_mask = rasterize_strokes(build_strokes(scale=FULLBLEED_SCALE), size)
    mark = Image.new("RGBA", (size, size), (*INK, 255))
    mark.putalpha(fullbleed_mask)
    stencil = Image.new("RGBA", (size, size), (0, 0, 0, 255))
    stencil.putalpha(fullbleed_mask)

    return {"flat": flat, "mark": mark, "stencil": stencil}


@dataclass(frozen=True)
class IconTemplate:
    path: str
    size: int
    kind: str = "flat"
    scale: float = 1.0
    opaque: bool = False


SVG_SOURCE = "scripts/icons/libzora.svg"
DESKTOP_ICON = "src/Libzora.App/Assets/Icons/libzora.png"
WEBSITE_ICON = "website/assets/libzora.png"
TOUCH_ICON = "website/assets/apple-touch-icon.png"
COMPOSER_CONFIG = "scripts/macos/Libzora.icon/icon.json"
TEMPLATES = (
    IconTemplate(DESKTOP_ICON, 256),
    IconTemplate("src/Libzora.App/Assets/Icons/libzora-dock.png", 1024, scale=0.865),
    IconTemplate("src/Libzora.App/Assets/Icons/tray.png", 128, "stencil"),
    IconTemplate("scripts/macos/Libzora.icon/Assets/Mark.png", 1024, "mark"),
    IconTemplate("src/Libzora.Mobile.iOS/Assets.xcassets/AppIcon.appiconset/AppIcon.png", 1024, "mark", opaque=True),
    IconTemplate("src/Libzora.Mobile.Android/Resources/drawable-nodpi/app_icon.png", 256),
    IconTemplate("src/Libzora.Mobile.Android/Resources/drawable-nodpi/app_icon_foreground.png", 432, "mark", 72.0 / 108.0),
    IconTemplate(WEBSITE_ICON, 256),
    IconTemplate(TOUCH_ICON, 180, "mark", opaque=True),
)
ICO_VARIANTS = (
    ("src/Libzora.App/Assets/Icons/Libzora.ico", DESKTOP_ICON, (16, 20, 24, 32, 40, 48, 64, 128, 256)),
    ("website/favicon.ico", WEBSITE_ICON, (16, 32, 48, 256)),
)


def render_icon(template: IconTemplate) -> Image.Image:
    original = masters()[template.kind]
    length = round(template.size * template.scale)
    if template.kind in ("mark", "stencil"):
        # Resample alpha separately so constant RGB edges never pick up dark halos.
        alpha = original.getchannel("A").resize((length, length), Image.Resampling.LANCZOS)
        if template.kind == "stencil":
            # Remove very faint (up to 3/255) ringing in empty/full template areas.
            alpha = alpha.point(lambda value: 0 if value <= 3 else 255 if value >= 252 else value)
        rgb = (0, 0, 0) if template.kind == "stencil" else INK
        image = mask_to_colored_rgba(alpha, rgb)
    else:
        image = original.resize((length, length), Image.Resampling.LANCZOS)
    if template.scale != 1.0:
        padded = Image.new("RGBA", (template.size, template.size), (0, 0, 0, 0))
        offset = (template.size - length) // 2
        padded.alpha_composite(image, (offset, offset))
        image = padded
    if template.opaque:
        base = Image.new("RGBA", image.size, (*PLATE_RGB, 255))
        base.alpha_composite(image)
        image = base.convert("RGB")
    return image


def same_pixels(a: Image.Image, b: Image.Image) -> bool:
    return a.size == b.size and a.mode == b.mode and a.tobytes() == b.tobytes()


def encode_ico(image: Image.Image, sizes: tuple[int, ...]) -> bytes:
    data = BytesIO()
    image.save(data, "ICO", sizes=[(size, size) for size in sizes])
    return data.getvalue()


def composer_config() -> dict:
    """Use Apple's native Icon Composer white plate with a single crisp ink mark."""
    colour = ",".join(f"{value / 255:.6f}" for value in PLATE_RGB)
    return {
        "fill": {"solid": f"srgb:{colour},1.0"},
        "groups": [{
            "layers": [{
                "image-name": "Mark.png",
                "name": "Mark",
                "position": {"scale": 1, "translation-in-points": [0, 0]},
            }],
            "translucency": {"enabled": False, "value": 0.0},
        }],
        "supported-platforms": {"squares": "shared"},
    }


def generate(root: Path, check: bool = False) -> list[str]:
    images = {template.path: render_icon(template) for template in TEMPLATES}
    stale = []
    for path, image in images.items():
        target = root / path
        if check:
            if not target.exists():
                stale.append(path)
                continue
            with Image.open(target) as current:
                if not same_pixels(current, image):
                    stale.append(path)
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            image.save(target, "PNG", optimize=True)
            print(f"Updated {path}")
    for path, source_path, sizes in ICO_VARIANTS:
        data = encode_ico(images[source_path], sizes)
        target = root / path
        if check:
            if not target.exists():
                stale.append(path)
                continue
            with Image.open(target) as current, Image.open(BytesIO(data)) as expected:
                if current.ico.sizes() != expected.ico.sizes() or any(
                    not same_pixels(current.ico.getimage(size), expected.ico.getimage(size))
                    for size in expected.ico.sizes()
                ):
                    stale.append(path)
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            print(f"Updated {path}")

    svg_text = svg_document()
    svg_target = root / SVG_SOURCE
    if check:
        if not svg_target.exists() or svg_target.read_text(encoding="utf-8") != svg_text:
            stale.append(SVG_SOURCE)
    else:
        svg_target.parent.mkdir(parents=True, exist_ok=True)
        svg_target.write_text(svg_text, encoding="utf-8", newline="\n")
        print(f"Updated {SVG_SOURCE}")

    target = root / COMPOSER_CONFIG
    config = composer_config()
    if check:
        try:
            current = json.loads(target.read_text(encoding="utf-8"))
        except (FileNotFoundError, json.JSONDecodeError):
            current = None
        if current != config:
            stale.append(COMPOSER_CONFIG)
    else:
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(json.dumps(config, indent=2) + "\n", encoding="utf-8", newline="\n")
        print(f"Updated {COMPOSER_CONFIG}")
    return stale


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT, help="Export into a separate root for previews")
    parser.add_argument("--check", action="store_true", help="Verify all exports without changing files")
    args = parser.parse_args()
    stale = generate(args.output, check=args.check)
    if stale:
        for path in stale:
            print(f"Out-of-date icon: {path}")
        raise SystemExit(1)
    if args.check:
        print("All icon exports match the canonical vector book-linework model.")


if __name__ == "__main__":
    main()

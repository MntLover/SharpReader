#!/usr/bin/env python3
"""Check desktop UI catalogs for missing keys, empty values and fallbacks."""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import Counter
from pathlib import Path
from xml.etree import ElementTree as ET

NAMESPACE = "{http://schemas.microsoft.com/winfx/2006/xaml}"
LANGUAGES = ("zh-Hant", "en-US", "ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR")
HAN = re.compile(r"[㐀-鿿]")
PLACEHOLDER = re.compile(r"(?<!\{)\{([0-9]+)(?:,[+-]?[0-9]+)?(?::[^{}]+)?\}(?!\})")
# Product names, sample text and confirmation tokens intentionally stay as-is.
VERBATIM = {
    "简体中文", "繁體中文", "京华老宋体", "停用账号", "DELETE",
    "Chinese chapters (第 X 章 / 回 / 节)",
}
ALLOW_HAN = {"zh-Hant", "ja-JP", "ko-KR"}


def read(path: Path) -> dict[str, str]:
    return {
        element.attrib[NAMESPACE + "Key"]: element.text or ""
        for element in ET.parse(path).getroot().findall(NAMESPACE + "String")
    }


def check(root: Path, strict: bool) -> int:
    resources = root / "src/Libzora.App/Resources"
    chinese = read(resources / "Strings.zh-CN.axaml")
    english = read(resources / "Strings.en-US.axaml")
    failures: list[str] = []
    reports: list[str] = []

    if set(chinese) - set(english):
        failures.append(f"English catalog is missing {len(set(chinese) - set(english))} keys")

    for language in LANGUAGES:
        path = resources / f"Strings.{language}.axaml"
        if not path.exists():
            failures.append(f"[{language}] missing catalog: {path.name}")
            continue
        values = read(path)
        missing = set(chinese) - set(values)
        extra = set(values) - set(chinese)
        if missing:
            failures.append(f"[{language}] missing {len(missing)} keys, sample: {sorted(missing)[:5]}")
        if extra:
            failures.append(f"[{language}] {len(extra)} keys are not in the source catalog")
        empty = [key for key in chinese if not values.get(key, "").strip()]
        if empty:
            failures.append(f"[{language}] {len(empty)} empty values, sample: {empty[:5]}")

        fallback = 0
        for key, source in chinese.items():
            translated = values.get(key, "")
            if not translated:
                continue
            if translated == english.get(key) and source != translated and source not in VERBATIM:
                fallback += 1
            if (language not in ALLOW_HAN and HAN.search(translated)
                    and not HAN.search(english.get(key, "")) and source not in VERBATIM):
                failures.append(f"[{language}] untranslated Han text: {source!r} -> {translated!r}")
            if Counter(PLACEHOLDER.findall(source)) != Counter(PLACEHOLDER.findall(translated)):
                failures.append(f"[{language}] formatting arguments differ: {source!r} -> {translated!r}")
        reports.append(f"{language}: {len(values) - fallback}/{len(values)} translated, {fallback} English fallback")

    # Every literal source passed to UiText.Get/Localize must exist in the
    # catalog, otherwise English and every other language silently show Chinese.
    for path in sorted((root / "src").rglob("*.cs")):
        if "/obj/" in path.as_posix() or "/bin/" in path.as_posix() or "/Libzora.Mobile" in path.as_posix():
            continue
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r'UiText\.(?:Get|Localize)\(\s*"((?:[^"\\]|\\.)*)"', text):
            source = json.loads('"' + match.group(1) + '"')
            if source and source not in set(chinese.values()):
                line = text.count("\n", 0, match.start()) + 1
                failures.append(f"{path.relative_to(root)}:{line}: source missing from catalog: {source!r}")

    for report in reports:
        print(report)
    for failure in failures:
        print(failure)
    print(f"Desktop localization ({len(LANGUAGES) + 1} languages): {len(chinese)} source keys; {len(failures)} errors")
    if strict and any("English fallback" in line and not line.endswith("0 English fallback") for line in reports):
        return 1
    return int(bool(failures))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--strict", action="store_true", help="also fail on English fallbacks")
    args = parser.parse_args()
    return check(args.root.resolve(), args.strict)


if __name__ == "__main__":
    sys.exit(main())

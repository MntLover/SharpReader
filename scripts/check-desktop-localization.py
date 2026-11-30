#!/usr/bin/env python3
"""Check desktop UI catalogs for missing keys, empty values and fallbacks."""
from __future__ import annotations

import argparse
import hashlib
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
    "简体中文", "繁體中文", "京华老宋体", "Libzora", "停用账号", "DELETE",
    "Chinese chapters (第 X 章 / 回 / 节)",
}
ALLOW_HAN = {"zh-Hant", "ja-JP", "ko-KR"}


def read(path: Path) -> dict[str, str]:
    return {
        element.attrib[NAMESPACE + "Key"]: element.text or ""
        for element in ET.parse(path).getroot().findall(NAMESPACE + "String")
    }


def duplicate_keys(path: Path) -> dict[str, int]:
    counts = Counter(
        element.attrib[NAMESPACE + "Key"]
        for element in ET.parse(path).getroot().findall(NAMESPACE + "String")
    )
    return {key: count for key, count in counts.items() if count > 1}


def resource_key(source: str) -> str:
    digest = hashlib.sha256(source.encode("utf-8")).hexdigest()
    return f"Ui.Auto.{digest[:16].upper()}"


def check(root: Path, strict: bool) -> int:
    resources = root / "src/Libzora.App/Resources"
    chinese = read(resources / "Strings.zh-CN.axaml")
    english = read(resources / "Strings.en-US.axaml")
    failures: list[str] = []
    reports: list[str] = []

    for key, count in duplicate_keys(resources / "Strings.zh-CN.axaml").items():
        failures.append(f"[zh-CN] duplicate resource key {key!r} ({count} entries)")
    for key, count in duplicate_keys(resources / "Strings.en-US.axaml").items():
        failures.append(f"[en-US] duplicate resource key {key!r} ({count} entries)")

    if set(chinese) - set(english):
        failures.append(f"English catalog is missing {len(set(chinese) - set(english))} keys")

    for language in LANGUAGES:
        path = resources / f"Strings.{language}.axaml"
        if not path.exists():
            failures.append(f"[{language}] missing catalog: {path.name}")
            continue
        values = read(path)
        for key, count in duplicate_keys(path).items():
            failures.append(f"[{language}] duplicate resource key {key!r} ({count} entries)")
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
            if language != "en-US" and translated == english.get(key) and source != translated and source not in VERBATIM:
                fallback += 1
            if (language not in ALLOW_HAN and HAN.search(translated)
                    and not HAN.search(english.get(key, "")) and source not in VERBATIM):
                failures.append(f"[{language}] untranslated Han text: {source!r} -> {translated!r}")
            if Counter(PLACEHOLDER.findall(source)) != Counter(PLACEHOLDER.findall(translated)):
                failures.append(f"[{language}] formatting arguments differ: {source!r} -> {translated!r}")
        reports.append(f"{language}: {len(values) - fallback}/{len(values)} translated, {fallback} English fallback")

    # UiText resolves literal sources by their stable hash key. The Chinese
    # display value may intentionally differ from that source (for example,
    # the short key "分" may display as "分钟"), so validate the resource key.
    # Report each missing source once with a small usage count.
    missing_sources: dict[str, list[str]] = {}
    for path in sorted((root / "src").rglob("*.cs")):
        if "/obj/" in path.as_posix() or "/bin/" in path.as_posix() or "/Libzora.Mobile" in path.as_posix():
            continue
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r'(?:UiText\.(?:Get|Localize)|T)\(\s*"((?:[^"\\]|\\.)*)"', text):
            source = json.loads('"' + match.group(1) + '"')
            if source and source not in VERBATIM and resource_key(source) not in chinese:
                line = text.count("\n", 0, match.start()) + 1
                location = f"{path.relative_to(root)}:{line}"
                missing_sources.setdefault(source, []).append(location)

    for source, locations in sorted(missing_sources.items()):
        key = resource_key(source)
        failures.append(
            f"source missing from catalog ({key}, {len(locations)} uses): {source!r}; first at {locations[0]}"
        )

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

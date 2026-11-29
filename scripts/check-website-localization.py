#!/usr/bin/env python3
"""Check the website translation files for key parity and untranslated rows."""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

LANGUAGES = ("zh-CN", "zh-Hant", "en-US", "ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR")
HAN = re.compile(r"[㐀-鿿]")
# Brand names and format tokens are intentionally identical everywhere.
VERBATIM_KEYS = {
    "headerGitHub", "footerGitHub", "signalFormats", "aboutPoint1",
    "aboutPoint2", "heroPlatformLinuxNote", "windowsTitle", "linuxTitle",
    "macTitle", "macArm64", "macX64", "linuxDebX64", "linuxDebArm64",
    "linuxTarX64", "linuxTarArm64", "aboutKicker", "membershipKicker",
    "changelogKicker", "downloadKicker", "featuresKicker", "libraryKicker",
    "readerKicker", "kindleKicker", "aiKicker", "faqKicker", "signalLocal",
    "signalKindle", "signalAi", "kindleTag1", "heroPlatformWindowsNote",
    "heroPlatformMacNote",
}


def check(root: Path) -> int:
    folder = root / "website/i18n"
    catalogs = {language: json.loads((folder / f"{language}.json").read_text(encoding="utf-8"))
                for language in LANGUAGES if (folder / f"{language}.json").exists()}
    missing_files = set(LANGUAGES) - set(catalogs)
    failures: list[str] = [f"missing translation file: {language}" for language in sorted(missing_files)]
    base = catalogs["zh-CN"]
    english = catalogs["en-US"]
    reports: list[str] = []

    for language in LANGUAGES:
        if language not in catalogs:
            continue
        catalog = catalogs[language]
        missing = sorted(set(base) - set(catalog))
        extra = sorted(set(catalog) - set(base))
        if missing:
            failures.append(f"[{language}] missing {len(missing)} keys: {missing[:8]}")
        if extra:
            failures.append(f"[{language}] {len(extra)} extra keys: {extra[:8]}")
        untranslated = 0
        for key, value in catalog.items():
            if not str(value).strip():
                failures.append(f"[{language}] empty value: {key}")
            if (language not in ("zh-CN", "zh-Hant", "ja-JP", "ko-KR", "en-US")
                    and HAN.search(str(value))
                    and key not in VERBATIM_KEYS):
                failures.append(f"[{language}] untranslated Han text: {key} -> {value!r}")
            if (language not in ("zh-CN", "en-US") and key not in VERBATIM_KEYS
                    and value == english.get(key)):
                untranslated += 1
        if language != "en-US":
            reports.append(f"{language}: {len(catalog) - untranslated}/{len(catalog)} translated, {untranslated} English fallback")

    html = (root / "website/index.html").read_text(encoding="utf-8")
    used = set(re.findall(r'data-i18n(?:-[a-z]+)?="([^"]+)"', html))
    for key in sorted(used - set(base)):
        failures.append(f"index.html references missing key: {key}")
    options = set(re.findall(r'<option value="([^"]+)"', html))
    if options != set(LANGUAGES):
        failures.append(f"language selector options differ: {sorted(options ^ set(LANGUAGES))}")

    for page in ("privacy", "terms"):
        legal = (root / f"website/{page}.html").read_text(encoding="utf-8")
        articles = set(re.findall(r'data-legal="([^"]+)"', legal))
        missing = sorted(set(LANGUAGES) - articles)
        if missing:
            reports.append(f"{page}: legal articles missing for {', '.join(missing)}")
        if 'data-legal-lang="zh"' in legal:
            failures.append(f"{page}: legacy data-legal-lang value")

    for report in reports:
        print(report)
    for failure in failures:
        print(failure)
    print(f"Website localization ({len(LANGUAGES)} languages): {len(base)} source keys; {len(failures)} errors")
    return int(bool(failures))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    return check(parser.parse_args().root.resolve())


if __name__ == "__main__":
    sys.exit(main())

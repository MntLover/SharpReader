#!/usr/bin/env python3
"""Translate the website's per-language JSON files in validated batches."""
from __future__ import annotations

import json
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

LANGUAGES = ("de-DE", "fr-FR", "es-ES", "it-IT", "pt-BR", "ja-JP", "ko-KR")
SHORT = {"de-DE": "de", "fr-FR": "fr", "es-ES": "es", "it-IT": "it", "pt-BR": "pt", "ja-JP": "ja", "ko-KR": "ko"}
SHORT_LANGUAGES = tuple(SHORT.values())
PLACEHOLDER = re.compile(r"(?<!\{)\{([0-9]+)(?:,[+-]?[0-9]+)?(?::[^{}]+)?\}(?!\})")
HAN = re.compile(r"[㐀-鿿]")
SKIP = {
    "headerGitHub", "footerGitHub", "signalFormats", "aboutPoint1",
    "aboutPoint2", "heroPlatformLinuxNote", "windowsTitle", "linuxTitle",
    "macTitle", "macArm64", "macX64", "linuxDebX64", "linuxDebArm64",
    "linuxTarX64", "linuxTarArm64", "aboutKicker", "membershipKicker",
    "changelogKicker", "downloadKicker", "featuresKicker", "libraryKicker",
    "readerKicker", "kindleKicker", "aiKicker", "faqKicker", "signalLocal",
    "signalKindle", "signalAi", "kindleTag1", "heroPlatformWindowsNote",
    "heroPlatformMacNote",
}
PROMPT = """You are translating website copy for Libzora, a local-first ebook and Kindle app.
Translate the English strings into German (de), French (fr), Spanish (es), Italian (it), Brazilian Portuguese (pt), Japanese (ja), and Korean (ko).
Rules:
- Output ONLY one JSON object, no markdown fences, no commentary.
- Shape: {{"<English source>": {{"de": "...", "fr": "...", "es": "...", "it": "...", "pt": "...", "ja": "...", "ko": "..."}}}}
- Use every source string exactly as given as the JSON key.
- Preserve placeholders exactly. Do not translate: Libzora, Kindle, Kreader, GitHub, S3, WebDAV, iCloud, Calibre, EPUB, PDF, MOBI, AZW3, macOS, Windows, Linux, Android, iOS, GPL-3.0, Apple Silicon, Intel, ARM64, x64.
- Keep marketing copy natural and concise; do not add explanations.
Strings:
{payload}
"""


def extract_json(text: str) -> dict:
    text = text.strip()
    if text.startswith("```"):
        text = re.sub(r"^```[a-zA-Z]*\s*", "", text)
        text = re.sub(r"\s*```$", "", text)
    start, end = text.find("{"), text.rfind("}")
    if start < 0 or end <= start:
        raise ValueError("no JSON object in response")
    return json.loads(text[start:end + 1])


def valid(source: str, values: dict) -> bool:
    if set(values) != set(SHORT_LANGUAGES):
        return False
    expected = Counter(PLACEHOLDER.findall(source))
    for language in SHORT_LANGUAGES:
        text = values.get(language)
        if not isinstance(text, str) or not text.strip():
            return False
        if Counter(PLACEHOLDER.findall(text)) != expected:
            return False
        if language not in ("ja", "ko") and HAN.search(text):
            return False
    return True


def call(strings: list[str]) -> dict:
    prompt = PROMPT.format(payload=json.dumps(strings, ensure_ascii=False, indent=0))
    result = subprocess.run(["claude", "-p", prompt], capture_output=True, text=True, timeout=600)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or result.stdout.strip())
    return extract_json(result.stdout)


def translate(strings: list[str]) -> dict[str, dict]:
    if not strings:
        return {}
    accepted: dict[str, dict] = {}
    try:
        parsed = call(strings)
        accepted = {source: parsed[source] for source in strings if source in parsed and valid(source, parsed[source])}
        if len(accepted) == len(strings):
            return accepted
        missing = [source for source in strings if source not in accepted]
        print(f"  accepted {len(accepted)}/{len(strings)}, retrying {len(missing)}", flush=True)
    except Exception as error:  # noqa: BLE001
        print(f"  batch failed ({len(strings)} strings): {error}", flush=True)
        missing = strings
    if len(missing) > 1:
        half = len(missing) // 2
        accepted.update(translate(missing[:half]))
        accepted.update(translate(missing[half:]))
    return accepted


def main() -> int:
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--batch-size", type=int, default=40)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    folder = root / "website/i18n"
    english = json.loads((folder / "en-US.json").read_text(encoding="utf-8"))
    catalogs = {language: json.loads((folder / f"{language}.json").read_text(encoding="utf-8"))
                for language in LANGUAGES}
    pending = [(key, value) for key, value in english.items()
               if key not in SKIP and value.strip()
               and any(catalogs[language].get(key) == value for language in LANGUAGES)]
    print(f"{len(pending)} website strings need translation", flush=True)
    batches = [pending[index:index + args.batch_size] for index in range(0, len(pending), args.batch_size)]
    for index, batch in enumerate(batches, 1):
        print(f"batch {index}/{len(batches)}: {len(batch)}", flush=True)
        results = translate([value for _, value in batch])
        for key, value in batch:
            translated = results.get(value)
            if not translated:
                continue
            for language in LANGUAGES:
                catalogs[language][key] = translated[SHORT[language]]
        for language in LANGUAGES:
            (folder / f"{language}.json").write_text(
                json.dumps(catalogs[language], ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())

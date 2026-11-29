#!/usr/bin/env python3
"""Translate the remaining desktop sources in validated batches.

The script never invents keys: it reads the Simplified Chinese source catalog,
asks for the exact English source string, and writes the result back into the
desktop-only translation maps keyed by that Chinese source. Batch output is
validated for key coverage and formatting placeholders before it is accepted.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import time
from collections import Counter
from pathlib import Path
from xml.etree import ElementTree as ET

NAMESPACE = "{http://schemas.microsoft.com/winfx/2006/xaml}"
LANGUAGES = ("de-DE", "fr-FR", "es-ES", "it-IT", "pt-BR", "ja-JP", "ko-KR")
SHORT = {"de-DE": "de", "fr-FR": "fr", "es-ES": "es", "it-IT": "it", "pt-BR": "pt", "ja-JP": "ja", "ko-KR": "ko"}
SHORT_LANGUAGES = tuple(SHORT.values())
PLACEHOLDER = re.compile(r"(?<!\{)\{([0-9]+)(?:,[+-]?[0-9]+)?(?::[^{}]+)?\}(?!\})")
HAN = re.compile(r"[㐀-鿿]")
# Terms the app and brand keep in English in every language.
GLOSSARY = (
    "Libzora, Kindle, Kreader, GitHub, GitHub Issues, S3, WebDAV, iCloud, "
    "Calibre, KFX, EPUB, PDF, MOBI, AZW3, TXT, SQLite, API, URL, TLS, SHA-256, "
    "Amazon, Apple, macOS, Windows, Linux, iOS, Android, QQ, AI, TTS, UUID"
)
PROMPT = """You are translating user-interface copy for Libzora, a local-first ebook and Kindle desktop app.
Translate the English strings into German (de), French (fr), Spanish (es), Italian (it), Brazilian Portuguese (pt), Japanese (ja), and Korean (ko).
Rules:
- Output ONLY one JSON object, no markdown fences and no commentary.
- Shape: {{"<English source>": {{"de": "...", "fr": "...", "es": "...", "it": "...", "pt": "...", "ja": "...", "ko": "..."}}}}
- Use every source string exactly as given as the JSON key.
- Preserve every placeholder such as {{0}}, {{1}}, {{0:0}}, {{0:yyyy/MM/dd}} exactly, including braces and format specifiers.
- Do not translate these terms: {glossary}.
- Keep the wording concise and natural for desktop UI. Do not add explanations.
- If a string is only punctuation or a format token, keep it unchanged.
Strings:
{payload}
"""


def read_catalog(path: Path) -> dict[str, str]:
    return {
        element.attrib[NAMESPACE + "Key"]: element.text or ""
        for element in ET.parse(path).getroot().findall(NAMESPACE + "String")
    }


def load_json(path: Path) -> dict[str, str]:
    if not path.exists():
        return {}
    return json.loads(path.read_text(encoding="utf-8"))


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


def call_model(strings: list[str], glossary: str) -> dict:
    payload = json.dumps(strings, ensure_ascii=False, indent=0)
    prompt = PROMPT.format(glossary=glossary, payload=payload)
    result = subprocess.run(
        ["claude", "-p", prompt],
        capture_output=True,
        text=True,
        timeout=600,
    )
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or result.stdout.strip())
    return extract_json(result.stdout)


def translate_batch(strings: list[str], glossary: str) -> dict[str, dict]:
    accepted: dict[str, dict] = {}
    try:
        parsed = call_model(strings, glossary)
        accepted = {source: parsed[source] for source in strings if source in parsed and valid(source, parsed[source])}
        if len(accepted) == len(strings):
            return accepted
        missing = [source for source in strings if source not in accepted]
        print(f"  accepted {len(accepted)}/{len(strings)}, retrying {len(missing)}", flush=True)
    except Exception as error:  # noqa: BLE001 - the batch is retried smaller
        print(f"  batch failed: {error}", flush=True)
        missing = strings
    if len(missing) > 1:
        half = max(1, len(missing) // 2)
        accepted.update(translate_batch(missing[:half], glossary))
        accepted.update(translate_batch(missing[half:], glossary))
    return accepted


def merge_batches(root: Path) -> None:
    override_dir = root / "scripts/desktop-localization"
    auto_dir = override_dir / "auto"
    shared_dir = root / "src/Libzora.Mobile/Localization"
    overrides = {language: load_json(override_dir / f"Strings.{language}.json") for language in LANGUAGES}
    shared = {language: load_json(shared_dir / f"Strings.{language}.json") for language in LANGUAGES}
    for batch_path in sorted(auto_dir.glob("batch-*.json")) + sorted(auto_dir.glob("final-*.json")):
        for source, values in load_json(batch_path).items():
            if not isinstance(values, dict) or not valid(source, values):
                continue
            for language in LANGUAGES:
                overrides[language][source] = values[SHORT[language]]
    for language in LANGUAGES:
        (override_dir / f"Strings.{language}.json").write_text(
            json.dumps(overrides[language], ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"{language}: {len(overrides[language])} desktop-only entries "
              f"({len(set(overrides[language]) & set(shared[language]))} also in the shared catalog)", flush=True)
    generator_python = Path("/tmp/loc-venv/bin/python")
    subprocess.run([str(generator_python) if generator_python.exists() else sys.executable,
                    str(root / "scripts/generate-desktop-localization.py")], check=False)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--batch-size", type=int, default=80)
    parser.add_argument("--limit", type=int, default=0)
    parser.add_argument("--shard", type=int, default=0)
    parser.add_argument("--shards", type=int, default=1)
    parser.add_argument("--merge-only", action="store_true")
    parser.add_argument("--fill-gaps", action="store_true",
                        help="translate only sources still missing a language, into final-*.json")
    args = parser.parse_args()
    root = args.root.resolve()
    if args.merge_only:
        merge_batches(root)
        return 0
    resources = root / "src/Libzora.App/Resources"
    chinese = read_catalog(resources / "Strings.zh-CN.axaml")
    english = read_catalog(resources / "Strings.en-US.axaml")
    override_dir = root / "scripts/desktop-localization"
    auto_dir = override_dir / "auto"
    auto_dir.mkdir(parents=True, exist_ok=True)
    shared_dir = root / "src/Libzora.Mobile/Localization"

    # Build the map of Chinese source -> English and decide what is already
    # translated in every target language.
    sources: dict[str, str] = {}
    for key, source in chinese.items():
        english_value = english.get(key, "")
        if not english_value or english_value == source:
            continue
        sources[source] = english_value

    override = {language: load_json(override_dir / f"Strings.{language}.json") for language in LANGUAGES}
    shared = {language: load_json(shared_dir / f"Strings.{language}.json") for language in LANGUAGES}
    pending = []
    for source, english_value in sources.items():
        if all(source in override[language] or source in shared[language] for language in LANGUAGES):
            continue
        # AI system prompts are instructions, not interface copy; keep the
        # English source instead of translating model behaviour. Long consent
        # and help text is still translated, because users read it directly.
        if ("Kreader AI" in source or source.startswith("你是")
                or source.startswith("当前任务") or source.startswith("优先结合相关书籍片段")
                or source.startswith("请根据抽样原文") or source.startswith("请使用")):
            continue
        pending.append((source, english_value))
    print(f"{len(pending)} sources need at least one language", flush=True)
    if args.limit:
        pending = pending[: args.limit]

    batches = [pending[index:index + args.batch_size] for index in range(0, len(pending), args.batch_size)]
    for number, batch in enumerate(batches, 1):
        if number % args.shards != args.shard:
            continue
        if args.fill_gaps:
            batch_path = auto_dir / f"final-{args.shard}-{number:03d}.json"
        else:
            batch_path = auto_dir / f"batch-{number:03d}.json"
        if batch_path.exists():
            continue
        print(f"batch {number}/{len(batches)}: {len(batch)} strings", flush=True)
        strings = [english_value for _, english_value in batch]
        results = translate_batch(strings, GLOSSARY)
        parsed = {source: values for source, english_value in batch
                  for values in [results.get(english_value)] if values}
        batch_path.write_text(json.dumps(parsed, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"  wrote {len(parsed)}/{len(batch)}", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Add translated legal-page articles while preserving the HTML structure.

Only the visible text is translated. Tags, attributes, hrefs and the QQ group
number are kept unchanged. Traditional Chinese is produced by script conversion
so it stays consistent with the existing Chinese article.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

LANGUAGES = {
    "de-DE": "German",
    "fr-FR": "French",
    "es-ES": "Spanish",
    "it-IT": "Italian",
    "pt-BR": "Brazilian Portuguese",
    "ja-JP": "Japanese",
    "ko-KR": "Korean",
}
TAGS = ("p", "h2", "h3", "ul", "ol", "li", "a", "strong", "em")
PROMPT = """Translate the visible text of this HTML fragment into {language}.
Rules:
- Output ONLY the translated HTML fragment. No markdown fences, no commentary.
- Keep every HTML tag, attribute, class, href and the document structure exactly as given.
- Do not translate: Libzora, Kindle, Kreader, GitHub, GitHub Issues, S3, WebDAV, iCloud, Calibre, EPUB, PDF, MOBI, AZW3, macOS, Windows, Linux, Android, iOS, GPL-3.0, Apple, Amazon, QQ, 1109898894.
- Keep dates, e-mail addresses, URLs and legal section numbering unchanged.
- Do not add or remove sentences.
HTML:
{html}
"""


def strip_fences(text: str) -> str:
    text = text.strip()
    if text.startswith("```"):
        text = re.sub(r"^```[a-zA-Z]*\s*", "", text)
        text = re.sub(r"\s*```$", "", text)
    return text.strip()


def structure(html: str) -> tuple[dict[str, int], list[str], list[str]]:
    tags = {tag: len(re.findall(rf"<{tag}\b", html)) for tag in TAGS}
    hrefs = re.findall(r'href="([^"]+)"', html)
    classes = re.findall(r'class="([^"]+)"', html)
    return tags, hrefs, classes


def translate(html: str, language: str) -> str:
    prompt = PROMPT.format(language=language, html=html)
    result = subprocess.run(["claude", "-p", prompt], capture_output=True, text=True, timeout=600)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.strip() or result.stdout.strip())
    translated = strip_fences(result.stdout)
    if structure(translated) != structure(html):
        raise ValueError("HTML structure changed")
    return translated


def convert_traditional(html: str) -> str:
    import zhconv  # type: ignore[import-not-found]

    glossary = (
        ("軟件", "軟體"), ("硬件", "硬體"), ("網絡", "網路"), ("默認", "預設"),
        ("信息", "資訊"), ("視頻", "影片"), ("設置", "設定"), ("數據", "資料"),
        ("賬號", "帳號"), ("登錄", "登入"), ("文件", "檔案"), ("加載", "載入"),
        ("導入", "匯入"), ("導出", "匯出"), ("打印", "列印"), ("屏幕", "螢幕"),
        ("服務器", "伺服器"), ("用戶", "使用者"), ("界面", "介面"), ("內置", "內建"),
        ("插件", "外掛"), ("支持", "支援"), ("鏈接", "連結"), ("保存", "儲存"),
        ("打開", "開啟"),
    )
    converted = zhconv.convert(html, "zh-hant")
    for mainland, taiwan in glossary:
        converted = converted.replace(mainland, taiwan)
    return converted


def patch(page: Path, language: str, html: str) -> None:
    text = page.read_text(encoding="utf-8")
    text = re.sub(rf'\s*<article data-legal="{re.escape(language)}"[^>]*>.*?</article>', "", text, flags=re.S)
    article = f'\n        <article data-legal="{language}" lang="{language}">{html}</article>'
    marker = "</div>\n    </main>"
    if marker not in text:
        raise ValueError(f"main marker not found in {page.name}")
    text = text.replace(marker, article + "\n      " + marker, 1)
    page.write_text(text, encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--page", choices=("privacy", "terms"), required=True)
    parser.add_argument("--language", choices=tuple(LANGUAGES) + ("zh-Hant",), required=True)
    args = parser.parse_args()
    root = args.root.resolve()
    page = root / f"website/{args.page}.html"
    text = page.read_text(encoding="utf-8")
    english = re.search(r'<article data-legal="en-US"[^>]*>(.*?)</article>', text, re.S)
    chinese = re.search(r'<article data-legal="zh-CN"[^>]*>(.*?)</article>', text, re.S)
    if not english or not chinese:
        raise SystemExit("source articles not found")
    if args.language == "zh-Hant":
        translated = convert_traditional(chinese.group(1))
    else:
        translated = translate(english.group(1), LANGUAGES[args.language])
    patch(page, args.language, translated)
    print(f"{args.page}: added {args.language}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

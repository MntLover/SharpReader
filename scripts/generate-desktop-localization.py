#!/usr/bin/env python3
"""Build the optional desktop UI catalogs from the shared translation memory.

Simplified Chinese is the source catalog and English is maintained by hand.
Every other shipped language is generated from three layers, highest first:

1. ``scripts/desktop-localization/Strings.<language>.json`` (desktop-only copy)
2. ``src/Libzora.Mobile/Localization/Strings.<language>.json`` (shared mobile copy)
3. the English catalog (explicit fallback so a missing entry never shows a
   Chinese key inside another language)
4. for Traditional Chinese only, a script conversion of the Chinese source

The generated ``Strings.<language>.axaml`` files are committed because the
Avalonia app loads them as ordinary resources. Re-run this script after
editing a translation map.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from xml.etree import ElementTree as ET
from xml.sax.saxutils import escape

NAMESPACE = "{http://schemas.microsoft.com/winfx/2006/xaml}"
LANGUAGES = ("zh-Hant", "ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR")

# zhconv converts the script but keeps mainland vocabulary. These terms follow
# the wording already used by the iOS Traditional Chinese catalog.
TRADITIONAL_GLOSSARY = (
    ("軟件", "軟體"), ("硬件", "硬體"), ("網絡", "網路"), ("默認", "預設"),
    ("信息", "資訊"), ("視頻", "影片"), ("音頻", "音訊"), ("設置", "設定"),
    ("數據", "資料"), ("賬號", "帳號"), ("登錄", "登入"), ("文件", "檔案"),
    ("加載", "載入"), ("導入", "匯入"), ("導出", "匯出"), ("打印", "列印"),
    ("屏幕", "螢幕"), ("鼠標", "滑鼠"), ("光標", "游標"), ("內存", "記憶體"),
    ("磁盤", "磁碟"), ("服務器", "伺服器"), ("互聯網", "網際網路"),
    ("質量", "品質"), ("智能", "智慧"), ("支持", "支援"), ("鏈接", "連結"),
    ("刷新", "重新整理"), ("搜索", "搜尋"), ("保存", "儲存"), ("在線", "線上"),
    ("用戶", "使用者"), ("註冊", "註冊"), ("郵箱", "電子郵件"), ("短信", "簡訊"),
    ("界面", "介面"), ("進程", "程序"), ("線程", "執行緒"), ("內置", "內建"),
    ("插件", "外掛"), ("光盤", "光碟"), ("粘貼", "貼上"), ("剪切", "剪下"),
    ("選項卡", "分頁"), ("標簽", "標籤"), ("服務端", "伺服器端"), ("客戶端", "用戶端"),
    ("分頁", "分頁"),
)


def read_catalog(path: Path) -> dict[str, str]:
    return {
        element.attrib[NAMESPACE + "Key"]: element.text or ""
        for element in ET.parse(path).getroot().findall(NAMESPACE + "String")
    }


def read_json(path: Path) -> dict[str, str]:
    if not path.exists():
        return {}
    return json.loads(path.read_text(encoding="utf-8"))


def convert_traditional(source: str) -> str | None:
    try:
        import zhconv  # type: ignore[import-not-found]
    except ImportError:
        return None
    converted = zhconv.convert(source, "zh-hant")
    for mainland, taiwan in TRADITIONAL_GLOSSARY:
        converted = converted.replace(mainland, taiwan)
    return converted


def build_language(
    language: str,
    chinese: dict[str, str],
    english: dict[str, str],
    shared: dict[str, str],
    overrides: dict[str, str],
    existing: dict[str, str],
) -> tuple[dict[str, str], int]:
    values: dict[str, str] = {}
    missing = 0
    for key, source in chinese.items():
        translated = overrides.get(source) or shared.get(source)
        if not translated and language == "zh-Hant":
            # Keep the committed conversion when zhconv is not installed
            # instead of silently replacing Traditional Chinese with English.
            translated = convert_traditional(source) or existing.get(key)
        if not translated:
            translated = english.get(key) or source
            missing += 1
        values[key] = translated
    return values, missing


def write_catalog(path: Path, values: dict[str, str]) -> None:
    lines = [
        '<ResourceDictionary xmlns="https://github.com/avaloniaui" '
        'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">'
    ]
    for key, value in values.items():
        lines.append(f'    <x:String x:Key="{key}">{escape(value)}</x:String>')
    lines.append("</ResourceDictionary>")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--check", action="store_true", help="report coverage without writing")
    args = parser.parse_args()
    root = args.root.resolve()
    resources = root / "src/Libzora.App/Resources"
    chinese = read_catalog(resources / "Strings.zh-CN.axaml")
    english = read_catalog(resources / "Strings.en-US.axaml")
    shared_dir = root / "src/Libzora.Mobile/Localization"
    override_dir = root / "scripts/desktop-localization"

    for language in LANGUAGES:
        shared = read_json(shared_dir / f"Strings.{language}.json")
        overrides = read_json(override_dir / f"Strings.{language}.json")
        existing_path = resources / f"Strings.{language}.axaml"
        existing = read_catalog(existing_path) if existing_path.exists() else {}
        values, missing = build_language(language, chinese, english, shared, overrides, existing)
        total = len(values)
        print(f"{language}: {total - missing}/{total} translated, {missing} English fallback")
        if not args.check:
            write_catalog(resources / f"Strings.{language}.axaml", values)
    return 0


if __name__ == "__main__":
    sys.exit(main())

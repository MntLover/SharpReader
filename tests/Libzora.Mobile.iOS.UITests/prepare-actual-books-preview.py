#!/usr/bin/env python3
"""Import every supplied EPUB/PDF/TXT/MOBI into an isolated real-app test library."""
import argparse
import json
from pathlib import Path
import plistlib
import shutil
import struct
import subprocess
import tempfile
import zipfile

BUNDLE = "com.kingstacker.libzora.actualbookscheck"
EXTENSIONS = {".epub", ".pdf", ".txt", ".mobi", ".azw3"}


def run(*args):
    return subprocess.check_output(args, text=True).strip()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app", required=True, type=Path)
    parser.add_argument("--simulator", required=True)
    parser.add_argument("--books-root", required=True, type=Path)
    parser.add_argument("--results", required=True, type=Path)
    parser.add_argument("--group", action="append", required=True, help="Source subfolder to include; repeat for each group")
    parser.add_argument("--preserve-data", action="store_true")
    args = parser.parse_args()
    app = args.app.resolve(strict=True)
    output = args.results.resolve()
    output.mkdir(parents=True, exist_ok=args.preserve_data)
    working = Path(tempfile.mkdtemp(prefix="libzora-actual-books-"))
    preview = working / "ActualBooksPreview.app"
    shutil.copytree(app, preview)

    def rename(bundle, identifier):
        info_path = bundle / "Info.plist"
        info = plistlib.loads(info_path.read_bytes())
        info["CFBundleIdentifier"] = identifier
        if bundle == preview:
            info["CFBundleDisplayName"] = "阅读实书验证"
        info_path.write_bytes(plistlib.dumps(info, fmt=plistlib.FMT_BINARY))
        run("codesign", "--force", "--preserve-metadata=entitlements", "--identifier", identifier, "--sign", "-", str(bundle))

    widget = preview / "PlugIns/LibzoraWidgets.appex"
    if widget.exists():
        rename(widget, BUNDLE + ".widgets")
    rename(preview, BUNDLE)
    subprocess.run(["xcrun", "simctl", "terminate", args.simulator, BUNDLE], capture_output=True)
    run("xcrun", "simctl", "install", args.simulator, str(preview))
    container = Path(run("xcrun", "simctl", "get_app_container", args.simulator, BUNDLE, "data"))
    library = container / "Documents/Libzora"
    library.mkdir(parents=True, exist_ok=True)
    if not args.preserve_data:
        # Keep source data and scripts separate. Each input gets a new directory;
        # an unpacked EPUB is packaged here without modifying the user's copy.
        manifest = []
        source_root = args.books_root.resolve(strict=True)
        for name in args.group:
            group = (source_root / name).resolve(strict=True)
            group.relative_to(source_root)
            if not group.is_dir():
                parser.error("Each source group must be a directory.")
            for source in sorted(group.iterdir()):
                if source.suffix.lower() not in EXTENSIONS:
                    continue
                source.resolve(strict=True).relative_to(source_root)
                staging = output / "sources" / f"input-{len(manifest) + 1:03d}"
                staging.mkdir(parents=True)
                target = staging / source.name
                if source.is_dir():
                    if source.suffix.lower() != ".epub":
                        continue
                    with zipfile.ZipFile(target, "w") as epub:
                        epub.write(source / "mimetype", "mimetype", compress_type=zipfile.ZIP_STORED)
                        for entry in sorted(source.rglob("*")):
                            if entry.is_file() and entry.name != "mimetype" and entry.name != ".DS_Store":
                                entry.resolve(strict=True).relative_to(source.resolve(strict=True))
                                epub.write(entry, entry.relative_to(source).as_posix(), compress_type=zipfile.ZIP_DEFLATED)
                else:
                    shutil.copy2(source, target)
                manifest.append({"Path": str(target), "Source": str(source), "Group": group.name})
        manifest_path = output / "sources.json"
        manifest_path.write_text(json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
        harness = Path(__file__).with_name("ActualBookImportHarness") / "ActualBookImportHarness.csproj"
        subprocess.run(["dotnet", "run", "--project", str(harness), "--no-build", "--",
                        str(library), str(manifest_path), str(output / "imports.json")], check=True)
    preferences = library / "mobile-preferences.json"
    current = json.loads(preferences.read_text()) if preferences.exists() else {}
    current.update({"OnboardingAccepted": True, "UiLanguage": "zh-CN", "ThemeMode": 1,
                    "ReaderFlowMode": 0, "ReaderVerticalWriting": False, "ReaderFontScale": 1.0,
                    "ReaderPageAnimation": 0, "StackBookSeries": False, "PrecacheOnImport": True})
    preferences.write_text(json.dumps(current), encoding="utf-8")
    imports_path = output / "imports.json"
    imports = json.loads(imports_path.read_text())
    for row in imports:
        row["Protected"] = False
        source = Path(row["Source"])
        if source.suffix.lower() in {".mobi", ".azw3"}:
            # Read the same PalmDOC encryption marker as the production reader.
            # No content is decrypted or DRM bypassed.
            with source.open("rb") as file:
                header = file.read(82)
                if len(header) == 82:
                    record_offset = struct.unpack_from(">I", header, 78)[0]
                    file.seek(record_offset)
                    record = file.read(20)
                    if len(record) == 20 and record[16:20] == b"MOBI":
                        row["Protected"] = struct.unpack_from(">H", record, 12)[0] != 0
    imports_path.write_text(json.dumps(imports, ensure_ascii=False, indent=2), encoding="utf-8")
    unique = len({row["BookId"] for row in imports if row["Succeeded"]})
    print(f"Actual source files={len(imports)} unique imported books={unique}; results={output}; temporary app={preview}")


if __name__ == "__main__":
    main()

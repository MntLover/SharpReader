#!/usr/bin/env python3
"""Populate simulator book libraries from the maintainer's book collection.

Simulator builds shown to the maintainer must contain the real books and
dictionaries from ``$HOME/Developer/books`` and ``$HOME/Developer/词典``.
This script installs the newest simulator app into each target device (unless
``--no-install`` is given), seeds its data container through the app's own
import pipeline, and relaunches the app.

The library root keeps the user's existing books: identical files are skipped
by the app's importer, and same-name dictionaries are left untouched.
"""

import argparse
import subprocess
import sys
import time
from pathlib import Path
from typing import Optional

BUNDLE = "com.kingstacker.libzora"
TOOL = Path(__file__).resolve().parents[1] / "tools" / "Libzora.SimulatorLibraryTool"


def run(*command: str) -> str:
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout


def booted_simulators() -> list[str]:
    devices = []
    for line in run("xcrun", "simctl", "list", "devices", "booted").splitlines():
        if "(Booted)" in line:
            devices.append(line.split("(")[-2].split(")")[0])
    return devices


def seed(simulator: str, bundle: str, app: Optional[Path], books: Path, dictionaries: Path) -> int:
    subprocess.run(["xcrun", "simctl", "terminate", simulator, bundle], capture_output=True)
    if app is not None:
        subprocess.run(["xcrun", "simctl", "install", simulator, str(app)], check=True)
        # A fresh install settles its data container on first launch; importing
        # before that can land in the container iOS is about to replace.
        subprocess.run(["xcrun", "simctl", "launch", simulator, bundle], check=True, capture_output=True)
        time.sleep(3)
        subprocess.run(["xcrun", "simctl", "terminate", simulator, bundle], capture_output=True)
    # Let the app finish flushing and releasing its data lock; importing into
    # a still-running app lets its shutdown save overwrite the new books.
    time.sleep(2)
    container = Path(run("xcrun", "simctl", "get_app_container", simulator, bundle, "data"))
    root = container / "Documents" / "Libzora"
    result = subprocess.run(
        ["dotnet", "run", "--project", str(TOOL), "--", str(root), str(books), str(dictionaries)],
        text=True,
    )
    subprocess.run(["xcrun", "simctl", "launch", simulator, bundle], check=True, capture_output=True)
    return result.returncode


def main() -> int:
    home = Path.home()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--simulator", action="append", help="Simulator UUID; repeat for several (default: every booted device)")
    parser.add_argument("--bundle-id", default=BUNDLE)
    parser.add_argument("--app", type=Path, help="Simulator .app to install before seeding")
    parser.add_argument("--no-install", action="store_true", help="Seed the installed app without reinstalling it")
    parser.add_argument("--books-root", type=Path, default=home / "Developer" / "books")
    parser.add_argument("--dictionaries-root", type=Path, default=home / "Developer" / "词典")
    args = parser.parse_args()

    if not args.no_install and args.app is None:
        parser.error("Pass --app to install the newest build, or --no-install to seed the installed app.")
    for root in (args.books_root, args.dictionaries_root):
        if not root.is_dir():
            parser.error(f"Missing source folder: {root}")
    simulators = args.simulator or booted_simulators()
    if not simulators:
        parser.error("No booted simulators; boot one or pass --simulator.")

    status = 0
    for simulator in simulators:
        print(f"Seeding {simulator}", flush=True)
        status |= seed(simulator, args.bundle_id,
                       None if args.no_install else args.app,
                       args.books_root, args.dictionaries_root)
    return status


if __name__ == "__main__":
    sys.exit(main())

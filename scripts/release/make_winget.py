"""Fills the winget manifest for a release (P4).

Usage: python scripts/release/make_winget.py 0.13.0 path/to/PackWhisper-Setup.exe
Copies manifests/winget/<latest>/ to manifests/winget/<version>/, sets the version, URL and SHA-256.
"""
from __future__ import annotations

import hashlib
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / "manifests" / "winget"


def main(version: str, exe: str) -> None:
    sha = hashlib.sha256(Path(exe).read_bytes()).hexdigest().upper()
    template = sorted((p for p in ROOT.iterdir() if p.is_dir()), key=lambda p: [int(x) for x in p.name.split(".")])[-1]
    target = ROOT / version
    if target.exists():
        shutil.rmtree(target)
    target.mkdir()
    for src in template.iterdir():
        text = src.read_text(encoding="utf-8")
        text = re.sub(r"PackageVersion: .*", f"PackageVersion: {version}", text)
        text = re.sub(r"/download/v[^/]+/", f"/download/v{version}/", text)
        text = re.sub(r"InstallerSha256: .*", f"InstallerSha256: {sha}", text)
        (target / src.name).write_text(text, encoding="utf-8")
    print(f"{target} sha256={sha}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])

#!/usr/bin/env python3
"""Builds content/oui/oui.tsv, the MAC prefix to vendor table used by the LAN discovery tool (J4).

The data is the IEEE OUI registry as packaged on npm (oui-data, BSD-2-Clause). Only the first
line of each registry entry (the vendor name) is kept. Run:

    python scripts/oui/build_oui.py --out content/oui

Format: one "PREFIX<TAB>Vendor" line per entry, PREFIX being 6, 7 or 9 upper-case hex digits.
"""
import argparse
import json
import os
import subprocess
import sys
import tarfile
import tempfile

PACKAGE = "oui-data"
VERSION = "2.1.74"  # pinned so a release is reproducible

ATTRIBUTION = (
    "MAC vendor data: IEEE Registration Authority OUI registry, packaged by the oui-data npm package "
    "(BSD-2-Clause, https://github.com/silverwind/oui-data).\n"
)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(os.path.dirname(__file__), "..", "..", "content", "oui"))
    ap.add_argument("--source", help="folder that already holds index.json")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        src = a.source
        if not src:
            subprocess.run(["npm", "pack", f"{PACKAGE}@{VERSION}", "--silent"], cwd=tmp, check=True, shell=(os.name == "nt"))
            tgz = next(n for n in os.listdir(tmp) if n.endswith(".tgz"))
            with tarfile.open(os.path.join(tmp, tgz)) as t:
                t.extractall(tmp, filter="data")
            src = os.path.join(tmp, "package")
        data = json.load(open(os.path.join(src, "index.json"), encoding="utf-8"))
    lines = []
    for prefix in sorted(data):
        vendor = data[prefix].split("\n")[0].strip().replace("\t", " ")
        if vendor:
            lines.append(f"{prefix.upper()}\t{vendor}")
    with open(os.path.join(a.out, "oui.tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    with open(os.path.join(a.out, "ATTRIBUTION.txt"), "w", encoding="utf-8") as f:
        f.write(ATTRIBUTION)
    print(f"wrote {len(lines)} vendors to {a.out}")


if __name__ == "__main__":
    sys.exit(main())

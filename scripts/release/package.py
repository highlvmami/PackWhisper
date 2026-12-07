#!/usr/bin/env python3
"""
Builds the release assets from a published install layout (section 14 / 15, H5):

  packwhisper-<id>-<version>.zip   one ZIP per component (deploy/components.json)
  manifest.json                    what the app, updater and installer read
  PackWhisper-Portable-<ver>.zip   every component + portable.flag + install.json (Kind=Portable)
  PackWhisper-Offline-<ver>.zip    setup + manifest + all component ZIPs (no internet needed)

A component keeps its previous version when its content hash did not change, so updates
only download components that really changed.

usage: package.py --layout DIR --installer EXE --version 1.2.3 --repo owner/name --tag v1.2.3
                  --out DIR [--previous-manifest FILE] [--min-supported X] [--changelog-tr F] [--changelog-en F]
"""
import argparse
import fnmatch
import hashlib
import json
import os
import shutil
import sys
import zipfile
from datetime import datetime, timezone

FIXED_TIME = (2020, 1, 1, 0, 0, 0)  # reproducible ZIPs: same content -> same bytes


def files_of(layout):
    for root, _, names in os.walk(layout):
        for name in names:
            full = os.path.join(root, name)
            yield os.path.relpath(full, layout).replace(os.sep, "/")


def owner(path, components):
    """First non-core component whose prefix/pattern matches; otherwise core."""
    for c in components:
        if c["id"] == "core":
            continue
        for p in c["paths"]:
            if (p.endswith("/") and path.startswith(p)) or fnmatch.fnmatch(path, p):
                return c["id"]
    return "core"


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def content_hash(layout, paths):
    h = hashlib.sha256()
    for p in sorted(paths):
        h.update(p.encode() + b"\0")
        h.update(sha256_file(os.path.join(layout, p)).encode())
    return h.hexdigest()


def write_zip(target, layout, paths, extra=None):
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for p in sorted(paths):
            info = zipfile.ZipInfo(p, FIXED_TIME)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            with open(os.path.join(layout, p), "rb") as f:
                z.writestr(info, f.read())
        for name, data in (extra or {}).items():
            info = zipfile.ZipInfo(name, FIXED_TIME)
            info.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(info, data)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--layout", required=True)
    ap.add_argument("--installer", required=True)
    ap.add_argument("--version", required=True)
    ap.add_argument("--repo", required=True)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--components", default=os.path.join(os.path.dirname(__file__), "..", "..", "deploy", "components.json"))
    ap.add_argument("--previous-manifest")
    ap.add_argument("--min-supported")
    ap.add_argument("--changelog-tr")
    ap.add_argument("--changelog-en")
    ap.add_argument("--npcap-min", default="1.70")
    a = ap.parse_args()

    components = json.load(open(a.components, encoding="utf-8"))["components"]
    previous = {}
    if a.previous_manifest and os.path.exists(a.previous_manifest):
        prev = json.load(open(a.previous_manifest, encoding="utf-8"))
        previous = {c["id"]: c for c in prev.get("components", [])}

    groups = {c["id"]: [] for c in components}
    for path in files_of(a.layout):
        groups[owner(path, components)].append(path)

    os.makedirs(a.out, exist_ok=True)
    base = f"https://github.com/{a.repo}/releases/download/{a.tag}/"
    entries = []
    for c in components:
        paths = groups[c["id"]]
        chash = content_hash(a.layout, paths)
        prev = previous.get(c["id"])
        version = prev["version"] if prev and prev.get("contentHash") == chash else a.version
        name = f"packwhisper-{c['id']}-{version}.zip"
        target = os.path.join(a.out, name)
        write_zip(target, a.layout, paths)
        installed = sum(os.path.getsize(os.path.join(a.layout, p)) for p in paths)
        entries.append({
            "id": c["id"],
            "name": c["name"],
            "description": c.get("description"),
            "required": bool(c.get("required")),
            "recommended": bool(c.get("recommended")),
            "version": version,
            "url": base + name,
            "sizeBytes": os.path.getsize(target),
            "installedSizeBytes": installed,
            "sha256": sha256_file(target),
            "contentHash": chash,
        })
        print(f"{c['id']:14} {version:10} {len(paths):5} files  {installed/1048576:8.1f} MB")

    setup_name = "PackWhisper-Setup.exe"
    shutil.copyfile(a.installer, os.path.join(a.out, setup_name))
    changelog = None
    if a.changelog_tr or a.changelog_en:
        read = lambda p: open(p, encoding="utf-8").read().strip() if p and os.path.exists(p) else ""
        changelog = {"tr": read(a.changelog_tr), "en": read(a.changelog_en)}

    manifest = {
        "app": {
            "version": a.version,
            "minSupportedVersion": a.min_supported,
            "releaseDate": datetime.now(timezone.utc).isoformat(),
            "changelog": changelog,
            "releaseNotesUrl": f"https://github.com/{a.repo}/releases/tag/{a.tag}",
        },
        "installer": {
            "version": a.version,
            "url": base + setup_name,
            "sizeBytes": os.path.getsize(os.path.join(a.out, setup_name)),
            "sha256": sha256_file(os.path.join(a.out, setup_name)),
        },
        "components": entries,
        "npcap": {"minVersion": a.npcap_min, "downloadPage": "https://npcap.com/#download"},
    }
    manifest = strip_none(manifest)
    manifest_json = json.dumps(manifest, ensure_ascii=False, indent=2)
    open(os.path.join(a.out, "manifest.json"), "w", encoding="utf-8").write(manifest_json)

    # Portable (H5): everything, plus the marker that keeps data in .\data and an install.json
    # so the portable copy can update itself too.
    install_state = {
        "appVersion": a.version,
        "kind": "Portable",
        "allUsers": False,
        "installedAt": datetime.now(timezone.utc).isoformat(),
        "components": [{"id": e["id"], "version": e["version"], "files": sorted(groups[e["id"]])} for e in entries],
    }
    all_files = [p for c in components for p in groups[c["id"]]]
    write_zip(os.path.join(a.out, f"PackWhisper-Portable-{a.version}.zip"), a.layout, all_files, {
        "portable.flag": "PackWhisper portable: data is stored in the 'data' folder next to the program.\n",
        "install.json": json.dumps(install_state, indent=2),
    })

    # Offline full package: setup next to manifest.json and the component ZIPs.
    offline = os.path.join(a.out, f"PackWhisper-Offline-{a.version}.zip")
    with zipfile.ZipFile(offline, "w", zipfile.ZIP_STORED) as z:
        folder = f"PackWhisper-Offline-{a.version}/"
        z.write(os.path.join(a.out, setup_name), folder + setup_name)
        z.writestr(folder + "manifest.json", manifest_json)
        for e in entries:
            name = e["url"].rsplit("/", 1)[1]
            z.write(os.path.join(a.out, name), folder + name)
    print("manifest, portable and offline packages written to", a.out)


def strip_none(value):
    if isinstance(value, dict):
        return {k: strip_none(v) for k, v in value.items() if v is not None}
    if isinstance(value, list):
        return [strip_none(v) for v in value]
    return value


if __name__ == "__main__":
    sys.exit(main())

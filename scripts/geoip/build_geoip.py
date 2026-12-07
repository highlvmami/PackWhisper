#!/usr/bin/env python3
"""Builds content/geoip/dbip-country.pwgeo from the DB-IP "IP to Country Lite" data.

The data is fetched from npm (@ip-location-db/dbip-country, DB-IP CC BY 4.0), which keeps the
release workflow independent of db-ip.com's download page. Run:

    python scripts/geoip/build_geoip.py --out content/geoip

File format: see src/PackWhisper.Tools/Geo/GeoIpDatabase.cs.
"""
import argparse
import csv
import os
import struct
import subprocess
import sys
import tarfile
import tempfile

PACKAGE = "@ip-location-db/dbip-country"
# Pinned so a release is reproducible; bump when you want fresher data.
VERSION = "2.3.2026060120"

ATTRIBUTION = (
    "IP geolocation data: IP to Country Lite by DB-IP.com, licensed under CC BY 4.0 "
    "(https://creativecommons.org/licenses/by/4.0/). https://db-ip.com\n"
)


def read_ranges(path, bits):
    """Yields (start, end, country) with addresses as integers; IPv6 keeps the upper 64 bits."""
    shift = 128 - 64 if bits == 128 else 0
    with open(path, newline="", encoding="utf-8") as f:
        for row in csv.reader(f):
            if len(row) < 3 or not row[2] or row[2] == "ZZ":
                continue
            yield int(row[0]) >> shift, int(row[1]) >> shift, row[2]


def normalise(ranges):
    """Sorted, disjoint, with neighbouring ranges of the same country merged."""
    out = []
    for s, e, c in sorted(ranges):
        if out and s <= out[-1][1]:
            # Truncating IPv6 to 64 bits can make neighbours touch: keep the earlier one intact.
            s = out[-1][1] + 1
            if s > e:
                continue
        if out and out[-1][2] == c and s == out[-1][1] + 1:
            out[-1] = (out[-1][0], e, c)
        else:
            out.append((s, e, c))
    return out


def write(path, v4, v6):
    countries = sorted({c for _, _, c in v4} | {c for _, _, c in v6})
    index = {c: i for i, c in enumerate(countries)}
    with open(path, "wb") as f:
        f.write(b"PWGEO1")
        f.write(struct.pack("<IIH", len(v4), len(v6), len(countries)))
        for c in countries:
            f.write(c.encode("ascii"))
        f.write(struct.pack(f"<{len(v4)}I", *(r[0] for r in v4)))
        f.write(struct.pack(f"<{len(v4)}I", *(r[1] for r in v4)))
        f.write(struct.pack(f"<{len(v4)}H", *(index[r[2]] for r in v4)))
        f.write(struct.pack(f"<{len(v6)}Q", *(r[0] for r in v6)))
        f.write(struct.pack(f"<{len(v6)}Q", *(r[1] for r in v6)))
        f.write(struct.pack(f"<{len(v6)}H", *(index[r[2]] for r in v6)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(os.path.dirname(__file__), "..", "..", "content", "geoip"))
    ap.add_argument("--source", help="folder that already holds dbip-country-ipv4-num.csv / -ipv6-num.csv")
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
        v4 = normalise(read_ranges(os.path.join(src, "dbip-country-ipv4-num.csv"), 32))
        v6 = normalise(read_ranges(os.path.join(src, "dbip-country-ipv6-num.csv"), 128))
        write(os.path.join(a.out, "dbip-country.pwgeo"), v4, v6)
    with open(os.path.join(a.out, "ATTRIBUTION.txt"), "w", encoding="utf-8") as f:
        f.write(ATTRIBUTION)
    print(f"wrote {len(v4)} IPv4 and {len(v6)} IPv6 ranges to {a.out}")


if __name__ == "__main__":
    sys.exit(main())

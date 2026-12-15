#!/usr/bin/env python3
"""Merge machine-translated chunks into content/i18n/<lang>.json.

Chunk files are tab separated: key, German text, Spanish text (one key per line).
A key that is missing keeps the English text at run time. Usage:
  merge_translations.py <chunk.tsv>... 
The script keeps the key order of en.json and checks that every {placeholder} survives.
"""
import json, re, sys, os

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "content", "i18n")
LANGS = {"de": 1, "es": 2}
PLACEHOLDER = re.compile(r"\{[A-Za-z0-9_]+\}")


def flat(o, p=""):
    for k, v in o.items():
        if isinstance(v, dict):
            yield from flat(v, p + k + ".")
        else:
            yield p + k, v


def rebuild(source, translated, prefix=""):
    """Same shape as en.json (including keys that contain dots), only with translated leaves."""
    out = {}
    for k, v in source.items():
        path = prefix + k
        if isinstance(v, dict):
            child = rebuild(v, translated, path + ".")
            if child:
                out[k] = child
        elif path in translated:
            out[k] = translated[path]
    return out


def read_chunk(path):
    rows = {}
    last = None
    for line in open(path, encoding="utf-8").read().split("\n"):
        if not line:
            continue
        cols = line.split("\t")
        if len(cols) >= 3:
            last = cols[0]
            rows[last] = [c.replace("\\n", "\n") for c in cols[1:3]]
        elif last:
            for i in (0, 1):
                rows[last][i] += "\n" + line
    return rows


def main(paths):
    en_tree = json.load(open(os.path.join(ROOT, "en.json"), encoding="utf-8"))
    en = dict(flat(en_tree))
    translations = {lang: {} for lang in LANGS}
    for p in paths:
        for key, cols in read_chunk(p).items():
            if key not in en:
                print("unknown key", key); continue
            for lang, idx in LANGS.items():
                text = cols[idx - 1]
                if set(PLACEHOLDER.findall(text)) != set(PLACEHOLDER.findall(en[key])):
                    print(f"placeholder mismatch [{lang}] {key}: {text!r}")
                    continue
                translations[lang][key] = text
    for lang in LANGS:
        target = os.path.join(ROOT, f"{lang}.json")
        existing = dict(flat(json.load(open(target, encoding="utf-8")))) if os.path.exists(target) else {}
        existing.update(translations[lang])
        with open(target, "w", encoding="utf-8") as f:
            f.write(json.dumps(rebuild(en_tree, existing), indent=2, ensure_ascii=False) + "\n")
        print(lang, len(existing), "of", len(en), "keys")


if __name__ == "__main__":
    main(sys.argv[1:])

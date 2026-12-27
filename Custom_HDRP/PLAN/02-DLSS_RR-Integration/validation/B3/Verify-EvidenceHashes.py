#!/usr/bin/env python3
"""Verify every repo and external evidence path recorded in B3 EvidenceHashes.txt."""
import argparse
import hashlib
import json
from pathlib import Path

DEFAULT_MANIFEST = Path(__file__).with_name("EvidenceHashes.txt")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", default=str(DEFAULT_MANIFEST))
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    manifest = Path(args.manifest)
    root = manifest.parents[2]
    verified, missing, mismatched = 0, [], []
    for line_number, line in enumerate(manifest.read_text(encoding="utf-8").splitlines(), 1):
        if not line.strip():
            continue
        parts = line.split("  ", 2)
        if len(parts) != 3:
            mismatched.append({"line": line_number, "tag": "", "path": line, "reason": "malformed"})
            continue
        expected, tag, recorded = parts
        path = Path(recorded)
        if not path.is_absolute():
            path = root / recorded
        if not path.is_file():
            missing.append({"line": line_number, "tag": tag, "path": recorded})
            continue
        actual = hashlib.sha256(path.read_bytes()).hexdigest()
        if actual != expected:
            mismatched.append({"line": line_number, "tag": tag, "path": recorded, "reason": "sha256 mismatch",
                               "expected": expected, "actual": actual})
        else:
            verified += 1
    ok = not missing and not mismatched and verified > 0
    result = {
        "verdict": "PASS" if ok else "FAIL",
        "manifest": str(manifest),
        "entriesVerified": verified,
        "missing": missing,
        "mismatched": mismatched,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"manifest: {manifest}",
        f"entries verified: {verified}, missing: {len(missing)}, mismatched: {len(mismatched)}",
    ]
    for item in missing:
        lines.append(f"MISSING line {item['line']} [{item['tag']}] {item['path']}")
    for item in mismatched:
        lines.append(f"MISMATCH line {item['line']} [{item['tag']}] {item['path']}: {item['reason']}")
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))
    raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()

# Watch BepInEx autoscore files and print PASS/NEEDS_WORK.
# Usage: python tools/watch_autoscore.py [--once] [--timeout 180]

from __future__ import annotations

import argparse
import time
from pathlib import Path

ROOT = Path(r"C:\Users\TFS\Documents\projects\White Knuckle\BepInEx")
SUMMARY = ROOT / "TheFloorIsLava-autoscore-summary.txt"
JSONL = ROOT / "TheFloorIsLava-autoscore.jsonl"


def read_summary() -> str:
    if not SUMMARY.exists():
        return ""
    return SUMMARY.read_text(encoding="utf-8-sig", errors="ignore")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--once", action="store_true")
    ap.add_argument("--timeout", type=float, default=180)
    args = ap.parse_args()

    print(f"watching {SUMMARY}")
    print(f"jsonl     {JSONL}")
    start = time.time()
    last = ""
    while True:
        text = read_summary()
        if text and text != last:
            safe = text.encode("ascii", errors="replace").decode("ascii")
            print("\n" + safe)
            last = text
            if "VERDICT:" in text and args.once:
                return 0 if "VERDICT: PASS" in text else 2
        if time.time() - start > args.timeout:
            if not last:
                print("TIMEOUT: no autoscore yet (is the game running with AutoScore=true?)")
                return 1
            print("TIMEOUT: last summary above")
            return 0 if "VERDICT: PASS" in last else 2
        time.sleep(2)


if __name__ == "__main__":
    raise SystemExit(main())

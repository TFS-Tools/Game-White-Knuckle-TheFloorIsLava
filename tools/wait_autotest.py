# Wait for AutoTest done file and print verdict.
from __future__ import annotations

import argparse
import time
from pathlib import Path

ROOT = Path(r"C:\Users\TFS\Documents\projects\White Knuckle\BepInEx")
DONE = ROOT / "TheFloorIsLava-autotest-done.txt"
SYN = ROOT / "TheFloorIsLava-synthetic.txt"


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--timeout", type=float, default=180)
    args = ap.parse_args()
    print(f"watching {DONE}")
    start = time.time()
    while time.time() - start < args.timeout:
        if DONE.exists():
            text = DONE.read_text(encoding="utf-8-sig", errors="ignore")
            print(text.encode("ascii", "replace").decode("ascii"))
            return 0 if "VERDICT: PASS" in text else 2
        if SYN.exists() and time.time() - start > 20:
            # show synthetic early progress
            syn = SYN.read_text(encoding="utf-8-sig", errors="ignore").strip()
            print("synthetic:", syn.encode("ascii", "replace").decode("ascii"))
        time.sleep(2)
    print("TIMEOUT waiting for autotest-done.txt")
    for p in (DONE, SYN, ROOT / "TheFloorIsLava-autoscore-summary.txt"):
        if p.exists():
            print("---", p.name, "---")
            print(p.read_text(encoding="utf-8-sig", errors="ignore").encode("ascii", "replace").decode("ascii"))
    return 1


if __name__ == "__main__":
    raise SystemExit(main())

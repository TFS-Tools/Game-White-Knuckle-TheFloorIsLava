# Offline lava coverage scorer — parses TheFloorIsLava-runtrace.txt
# Labels interesting HIT/MISS as floor vs wall and scores bake policies.

from __future__ import annotations

import re
import sys
from collections import Counter, defaultdict
from pathlib import Path

TRACE = Path(r"C:\Users\TFS\Documents\projects\White Knuckle\BepInEx\TheFloorIsLava-runtrace.txt")

FLOOR_RE = re.compile(
    r"(platform|grate|catwalk|floor|landing|runway|walkway|pipe_opening|opening|"
    r"bridge|gantry|section|beam|strut|ring_|pad|ground|collision|structure|"
    r"extending|vent_grate|vent_1|vent_2)",
    re.I,
)
WALL_RE = re.compile(
    r"(panel|wall|fence|hull|invisible|exterior|lod|cylinder|column_base|"
    r"crater|lowdetail|bigol|edgefence)",
    re.I,
)
# Silo body often wall; Silo walk pads may still be floors — treat bare Silo as wall.
SILO_WALL_RE = re.compile(r"^Silo(\.\d+)?$", re.I)

HIT_RE = re.compile(
    r"\[HIT\] OK:(\w+)\s+\w+\s+'([^']+)'\s+area=([0-9.]+)\s+thick=([0-9.]+)"
    r".*?size=\(([^)]+)\)|\[HIT\] OK:(\w+)\s+\w+\s+'([^']+)'\s+area=([0-9.]+)\s+thick=([0-9.]+)"
)
HIT_RE2 = re.compile(
    r"\[HIT\] OK:(\w+)\s+\w+\s+'([^']+)'\s+area=([0-9.]+)\s+thick=([0-9.]+)"
)
MISS_RE = re.compile(
    r"\[MISS\] (?:REJECT:(\w+)|FAIL:(\w+)|ZERO-BOUNDS).*?'([^']+)'"
    r"(?:.*?size=\(([^)]+)\))?.*?area=([0-9.]+)?.*?thick=([0-9.]+)?"
)
MISS_RE2 = re.compile(
    r"\[MISS\] (?:REJECT:(\w+)|FAIL:(\w+)|ZERO-BOUNDS).*?'([^']+)'"
    r".*?y=\[([0-9.-]+)\.\.([0-9.-]+)\].*?size=\(([^)]+)\).*?area=([0-9.]+)\s+thick=([0-9.]+)"
)
MISS_SIMPLE = re.compile(r"\[MISS\] (?:REJECT:(\w+)|FAIL:(\w+)|ZERO-BOUNDS).*?'([^']+)'")
COVER_RE = re.compile(
    r"\[COVER\] OK '([^']+)' built=(\d+) classified=(\d+)/(\d+).*?"
    r"interestingMiss=(\d+) interestingHit=(\d+)"
)
BAKE_MODE_RE = re.compile(r"\[BAKE\] begin '([^']+)'.*?mode=(\w+)")


def label(name: str) -> str:
    if WALL_RE.search(name) and not FLOOR_RE.search(name):
        return "wall"
    if SILO_WALL_RE.match(name):
        return "wall"
    if FLOOR_RE.search(name):
        return "floor"
    if name.lower().startswith("l_") or name.lower().startswith("lu_"):
        return "maybe_floor"
    return "other"


def parse_size(s: str | None):
    if not s:
        return None
    parts = [float(x) for x in s.split(",")]
    if len(parts) != 3:
        return None
    return parts


def wall_like_policy(name: str, size, thick: float | None, area: float | None, policy: str) -> str:
    """Return 'paint' or 'skip' for an interesting collider under a policy."""
    lab = label(name)
    n = name.lower()

    if policy == "A_ray_soft":
        # 1.17.1-ish: skip only exterior husks / huge
        if re.search(r"exterior|lod|invisible|lowdetail|skybox|edgefence|crater", n):
            return "skip"
        if size:
            fp = size[0] * size[2]
            if size[1] > 18 and fp > 400:
                return "skip"
        return "paint"

    if policy == "B_floordeck":
        # 1.18 current
        if lab == "wall":
            return "skip"
        if re.search(r"panel|wall|fence|cylinder|invisible", n):
            return "skip"
        if size:
            max_h = max(size[0], size[2])
            min_h = min(size[0], size[2])
            if size[1] > 3 and min_h < 1.4 and size[1] > min_h * 2.2:
                return "skip"
            if size[1] > 4 and size[1] > max_h * 1.1:
                return "skip"
            if "pipe" in n and size[1] > 12 and max_h < 6:
                return "skip"
            fp = size[0] * size[2]
            if size[1] > 14 and fp > 120 and not re.search(
                r"platform|grate|catwalk|floor|landing|opening|runway", n
            ):
                return "skip"
        return "paint"

    if policy == "C_hybrid":
        # Name walls only + extreme slabs; allow platforms/sections/struts;
        # skip only huge non-deck husks.
        if re.search(
            r"panel|wall|fence|invisible|exterior|lod|lowdetail|skybox|edgefence|crater|bigol|column_base|level_hull",
            n,
        ):
            return "skip"
        if n.endswith("hull") or SILO_WALL_RE.match(name):
            return "skip"
        if size:
            max_h = max(size[0], size[2])
            min_h = min(size[0], size[2])
            if size[1] > 5 and min_h < 0.95 and size[1] > max_h * 1.5:
                return "skip"
            if "pipe" in n and "opening" not in n and size[1] > 20 and max_h < 4:
                return "skip"
            fp = size[0] * size[2]
            deck = re.search(
                r"platform|grate|catwalk|floor|landing|opening|runway|bridge|gantry|section|strut|ring_|beam|collision|structure|vent",
                n,
            )
            if not deck and size[1] > 16 and fp > 200:
                return "skip"
        return "paint"

    if policy == "D_deck_only":
        if re.search(
            r"platform|grate|catwalk|floor|landing|opening|runway|walkway|extending|pipe_opening",
            n,
        ):
            return "paint"
        if size and thick is not None and thick < 2.8 and area is not None and area > 0.8:
            if size[1] < max(size[0], size[2]) * 0.85:
                return "paint"
        return "skip"

    return "paint"


def main():
    if not TRACE.exists():
        print("missing trace", TRACE)
        sys.exit(1)

    text = TRACE.read_text(encoding="utf-8", errors="ignore")
    lines = text.splitlines()

    # Focus on FloorDeck session: from first mode=FloorDeck bake to end
    start = 0
    for i, line in enumerate(lines):
        if "mode=FloorDeck" in line:
            start = i
            break
    session = lines[start:]

    fixtures = []  # dicts
    for line in session:
        m = HIT_RE2.search(line)
        if m:
            name = m.group(2)
            fixtures.append(
                {
                    "name": name,
                    "observed": "paint",
                    "area": float(m.group(3)),
                    "thick": float(m.group(4)),
                    "size": None,
                    "label": label(name),
                }
            )
            continue
        m = MISS_RE2.search(line)
        if m:
            reason = m.group(1) or m.group(2) or "ZERO"
            name = m.group(3)
            size = parse_size(m.group(6))
            fixtures.append(
                {
                    "name": name,
                    "observed": "skip",
                    "reason": reason,
                    "area": float(m.group(7)),
                    "thick": float(m.group(8)),
                    "size": size,
                    "label": label(name),
                }
            )
            continue
        m = MISS_SIMPLE.search(line)
        if m and "MISS" in line:
            reason = m.group(1) or m.group(2) or "ZERO"
            name = m.group(3)
            # try size from line
            sm = re.search(r"size=\(([^)]+)\)", line)
            am = re.search(r"area=([0-9.]+)", line)
            tm = re.search(r"thick=([0-9.]+)", line)
            fixtures.append(
                {
                    "name": name,
                    "observed": "skip",
                    "reason": reason,
                    "area": float(am.group(1)) if am else None,
                    "thick": float(tm.group(1)) if tm else None,
                    "size": parse_size(sm.group(1)) if sm else None,
                    "label": label(name),
                }
            )

    # Deduplicate by name keeping last
    by_name = {}
    for f in fixtures:
        by_name[f["name"]] = f
    fixtures = list(by_name.values())

    print(f"Session fixtures: {len(fixtures)} unique interesting names")
    by_lab = Counter(f["label"] for f in fixtures)
    print("labels:", dict(by_lab))

    policies = ["A_ray_soft", "B_floordeck", "C_hybrid", "D_deck_only"]
    print()
    print(f"{'policy':14} {'TP_floor':>8} {'FN_floor':>8} {'FP_wall':>8} {'TN_wall':>8} {'score':>8}")
    best = None
    best_score = -1e9
    for p in policies:
        tp = fn = fp = tn = 0
        for f in fixtures:
            decision = wall_like_policy(f["name"], f["size"], f["thick"], f["area"], p)
            lab = f["label"]
            if lab == "floor" or lab == "maybe_floor":
                if decision == "paint":
                    tp += 1
                else:
                    fn += 1
            elif lab == "wall":
                if decision == "paint":
                    fp += 1
                else:
                    tn += 1
        # Prefer floors covered, heavily penalize walls painted
        score = tp * 1.0 - fn * 1.2 - fp * 3.0 + tn * 0.3
        print(f"{p:14} {tp:8d} {fn:8d} {fp:8d} {tn:8d} {score:8.1f}")
        if score > best_score:
            best_score = score
            best = p

    print()
    print("WINNER:", best, "score", round(best_score, 1))

    # COVER aggregates in session
    covers = COVER_RE.findall("\n".join(session))
    if covers:
        built = sum(int(c[1]) for c in covers)
        miss = sum(int(c[4]) for c in covers)
        hit = sum(int(c[5]) for c in covers)
        print(f"COVER OK levels={len(covers)} sum_built={built} sum_intHit={hit} sum_intMiss={miss}")

    # Show floor FN under winner vs B
    print("\nFloor names skipped by B_floordeck but painted by C_hybrid:")
    for f in fixtures:
        if f["label"] not in ("floor", "maybe_floor"):
            continue
        b = wall_like_policy(f["name"], f["size"], f["thick"], f["area"], "B_floordeck")
        c = wall_like_policy(f["name"], f["size"], f["thick"], f["area"], "C_hybrid")
        if b == "skip" and c == "paint":
            print(f"  + {f['name']} size={f['size']} thick={f['thick']} area={f['area']}")

    print("\nWalls painted by C_hybrid:")
    for f in fixtures:
        if f["label"] != "wall":
            continue
        if wall_like_policy(f["name"], f["size"], f["thick"], f["area"], "C_hybrid") == "paint":
            print(f"  ! {f['name']} size={f['size']}")


if __name__ == "__main__":
    main()

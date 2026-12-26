"""Compare the same interval in two RA3 presentation traces, without smoothing spikes."""
import argparse
import bisect
import csv
import json
import math
from pathlib import Path


def read_trace(path):
    stamps, ticks = [], []
    finished = False
    with Path(path).open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.DictReader(stream)
        if any((rows.fieldnames or []).count(name) != 1 for name in ("ms", "logic")):
            raise ValueError("Expected ms,logic columns")
        for row in rows:
            try:
                if None in row:
                    raise ValueError("Unexpected extra column")
                ms, tick = float(row["ms"]), int(row["logic"])
            except (TypeError, ValueError) as error:
                raise ValueError(f"Malformed sample at line {rows.line_num}") from error
            if not math.isfinite(ms) or ms < 0 or tick < 0:
                raise ValueError(f"Invalid sample at line {rows.line_num}")
            if not tick:
                finished |= bool(ticks)
                continue
            if finished or ticks and (tick < ticks[-1] or ms <= stamps[-1]):
                raise ValueError(f"Non-monotonic trace at line {rows.line_num}")
            stamps.append(ms)
            ticks.append(tick)
    if len(stamps) < 2:
        raise ValueError("No match or too few samples")
    return stamps, ticks


def distribution(values):
    if not values:
        return None
    ordered = sorted(values)
    elapsed = math.fsum(values)
    return {
        "presentations": len(values),
        "seconds": round(elapsed / 1000, 4),
        "fps": round(1000 * len(values) / elapsed, 3),
        **{f"p{p}_ms": round(ordered[math.ceil(len(values) * p / 100) - 1], 3)
           for p in (50, 95, 99)},
        "max_ms": round(ordered[-1], 3),
        # Count strictly above each threshold. Allow sub-nanosecond roundoff
        # from subtracting two large absolute timestamps (input is in ms).
        **{f"over_{n}_ms": len(ordered) - bisect.bisect_right(ordered, n + 0.0000005)
           for n in (16.667, 33.333, 50, 100)}
    }


def interval(trace, start, stop):
    """Use first presentation of start up to, but excluding, first of stop."""
    stamps, ticks = trace
    if not 0 < start < stop:
        raise ValueError("Expected positive start below stop")
    lo, hi = (bisect.bisect_left(ticks, tick) for tick in (start, stop))
    if hi >= len(ticks) or ticks[lo] != start or ticks[hi] != stop:
        raise ValueError(f"Missing boundary of [{start}, {stop})")
    all_frames, moving = [], []
    holds, skipped = 0, 0
    i = lo
    while i < hi:
        j = bisect.bisect_right(ticks, ticks[i], i + 1, hi)
        skipped += ticks[j] - ticks[i] - 1
        durations = [stamps[n + 1] - stamps[n] for n in range(i, j)]
        all_frames.extend(durations)
        # Replays sometimes show the same simulation tick for many seconds.
        # Report the full result first. A separate estimate excludes only repeated
        # presents in such a group, never the transition to the next tick.
        if j - i >= 3 and stamps[j - 1] - stamps[i] >= 250:
            holds += 1
            moving.append(durations[-1])
        else:
            moving.extend(durations)
        i = j
    return {
        "start": start, "stop_exclusive": stop, "unobserved_ticks": skipped,
        "ticks_per_second": round((stop - start) * 1000 / (stamps[hi] - stamps[lo]), 4),
        "all": distribution(all_frames),
        "held_groups": holds,
        "held_seconds": round((math.fsum(all_frames) - math.fsum(moving)) / 1000, 4),
        "excluding_holds": distribution(moving)
    }


def compare(before, after, start, stop):
    a, b = (interval(t, start, stop) for t in (before, after))
    return {"before": a, "after": b,
            "fps_change_pct": {key: round(100 * (b[key]["fps"] / a[key]["fps"] - 1), 2)
                               for key in ("all", "excluding_holds")}}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path)
    parser.add_argument("after", type=Path)
    parser.add_argument("--range", dest="ranges", action="append", nargs=2,
                        metavar=("FIRST", "END"), type=int, required=True)
    args = parser.parse_args()
    try:
        a, b = read_trace(args.before), read_trace(args.after)
        print(json.dumps([compare(a, b, *r) for r in args.ranges], indent=2, allow_nan=False))
    except (OSError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Checks what the Godot renderer drew (poses.csv) against what the simulator said (capture.jsonl).

Usage: check-motion.py <folder written by godot-record.sh> [--trace <id>]
"""
import csv
import json
import math
import sys
from collections import defaultdict

ACCELERATION, DECELERATION = 2.5, 3.5  # The simulator's (AgentOptions), m/s2.
WIDTH = 1.8
FPS = 30
LANE = 3.25


def load(folder):
    snapshots = []
    with open(f"{folder}/capture.jsonl") as file:
        for line in file:
            at, text = line.split("\t", 1)
            snapshots.append((float(at), json.loads(text)))
    poses = defaultdict(list)
    with open(f"{folder}/poses.csv") as file:
        for row in csv.DictReader(file):
            poses[int(row["id"])].append(
                (int(row["frame"]), float(row["simtime"]), float(row["fx"]), float(row["fy"]),
                 float(row["bx"]), float(row["by"]), row["kind"], row["braking"] == "1"))
    return snapshots, poses


def corners(pose, length):
    _, _, fx, fy, bx, by, _, _ = pose
    d = math.hypot(fx - bx, fy - by) or 1
    ux, uy = (fx - bx) / d, (fy - by) / d
    return [(fx - ux * a - uy * s, fy - uy * a + ux * s) for a, s in
            ((0, WIDTH / 2), (0, -WIDTH / 2), (length, -WIDTH / 2), (length, WIDTH / 2))]


def overlap(a, b):
    """The depth two rectangles overlap (separating axis test), or 0."""
    depth = math.inf
    for shape in (a, b):
        for i in range(2):
            x1, y1 = shape[i]
            x2, y2 = shape[i + 1]
            length = math.hypot(x2 - x1, y2 - y1)
            nx, ny = (y1 - y2) / length, (x2 - x1) / length
            pa = [x * nx + y * ny for x, y in a]
            pb = [x * nx + y * ny for x, y in b]
            depth = min(depth, min(max(pa), max(pb)) - max(min(pa), min(pb)))
            if depth <= 0:
                return 0
    return depth


def drift(snapshots, data, poses, tick):
    """How far vehicles are drawn from where the data has them, in their lane, away from any node."""
    roads = snapshots[0][1]["Roads"]
    nodes = [(n["Position"]["X"], n["Position"]["Y"]) for n in roads["Nodes"]]
    lanes_now = {}  # (id, segment, forward) -> (lane, since when)
    ahead, aside = [], []
    for i, rows in poses.items():
        if rows[0][6] != "Vehicle":
            continue
        last = None
        for t in sorted(data[i]):
            a = data[i][t]
            road = a.get("OnRoad")
            if road:
                here = (road["Segment"], road["Forward"], road.get("Lane", 0))
                if last and here[:2] == last[0][:2] and here[2] != last[0][2]:
                    last = (here, t)
                elif not last or here[:2] != last[0][:2]:
                    last = (here, -math.inf)
            if a["State"] != 1 or not road or a["CurrentSpeed"] < 0.5:
                continue
            x, y, h = a["Position"]["X"], a["Position"]["Y"], a["Heading"]
            if any(math.hypot(x - nx, y - ny) < 16 for nx, ny in nodes):
                continue
            # The frame that shows this tick; one snapshot behind, so frames go by simulated time.
            row = min(rows, key=lambda r: abs(r[1] - t))
            if abs(row[1] - t) > tick / 4:
                continue
            dx, dy = row[2] - x, row[3] - y
            ahead.append((abs(dx * math.cos(h) + dy * math.sin(h)), i, t))
            # A change of lane takes up to 2 s to draw.
            if t - last[1] >= 2:
                right = dx * math.sin(h) - dy * math.cos(h)
                aside.append((abs(right - LANE * (road.get("Lane", 0) + 0.5)), i, t))
    print("\nDrawn against the data, travelling vehicles over 16 m from any node (metres):")
    for name, errors in (("along the road", ahead), ("off the middle of its lane", aside)):
        errors.sort()
        if errors:
            n = len(errors)
            print(f"  {name}: {n} samples, median {errors[n // 2][0]:.2f}, 99th percentile {errors[n * 99 // 100][0]:.2f}, "
                  f"over 1 m {sum(1 for e in errors if e[0] > 1)}, worst {errors[-1][0]:.2f} "
                  f"(a{errors[-1][1]} at t={errors[-1][2]:g})")


def data_overlaps(data, length):
    """The pairs that overlap even with each vehicle drawn straight, in its lane, exactly where the data has it."""
    ticks = defaultdict(list)
    for i, states in data.items():
        for t, a in states.items():
            road = a.get("OnRoad")
            # One yet to set off (standing at the start of its road) is drawn parked, not there.
            if (a["Kind"] != 1 or a["State"] != 1 or not road or road.get("IsPullingOut")
                    or (a["CurrentSpeed"] < 0.05 and road["Distance"] < 0.01)):
                continue
            h, right = a["Heading"], LANE * (road.get("Lane", 0) + 0.5)
            x, y = a["Position"]["X"] + math.sin(h) * right, a["Position"]["Y"] - math.cos(h) * right
            ticks[t].append((i, (0, 0, x, y, x - math.cos(h), y - math.sin(h), 0, 0)))
    found = set()
    for cars in ticks.values():
        for n, (i, a) in enumerate(cars):
            for j, b in cars[n + 1:]:
                if math.hypot(a[2] - b[2], a[3] - b[3]) < length + 2 and overlap(corners(a, length), corners(b, length)) > 1:
                    found.add(tuple(sorted((i, j))))
    return found


def main():
    folder = sys.argv[1]
    trace = int(sys.argv[sys.argv.index("--trace") + 1]) if "--trace" in sys.argv else None
    snapshots, poses = load(folder)
    length = snapshots[0][1]["VehicleLength"]
    tick = snapshots[0][1]["TickSeconds"]
    data = defaultdict(dict)  # id -> simtime -> agent
    for _, snapshot in snapshots:
        for agent in snapshot["Agents"]:
            data[agent["Id"]][snapshot["Tick"] * tick] = agent
    speed_up = max((s.get("PlaybackSpeed") or 0) for _, s in snapshots) or 1

    gaps = [b[0] - a[0] for a, b in zip(snapshots, snapshots[1:]) if b[1].get("PlaybackSpeed")]
    print(f"{len(snapshots)} snapshots; between frames of the run {min(gaps):.3f} to {max(gaps):.3f} s "
          f"(mean {sum(gaps) / len(gaps):.3f}); playback speed {speed_up}")

    print("\nSimulator data, per vehicle (speed change between consecutive ticks):")
    for i, ticks in sorted(data.items()):
        times = sorted(ticks)
        if ticks[times[0]]["Kind"] != 1:
            continue
        rates = [(ticks[b]["CurrentSpeed"] - ticks[a]["CurrentSpeed"]) / (b - a)
                 for a, b in zip(times, times[1:]) if ticks[a]["State"] == 1 and ticks[b]["State"] == 1]
        if rates:
            print(f"  a{i}: top speed {max(t['CurrentSpeed'] for t in ticks.values()):5.2f} m/s, "
                  f"speeding up at most {max(rates):5.2f}, braking at most {-min(rates):5.2f} m/s2")

    print("\nDrawn, per agent. Speeds are of the front point in m/s of simulated time, over half a tick:")
    for i, rows in sorted(poses.items()):
        kind = rows[0][6]
        jumps, backwards, frozen, parking = [], 0, 0, 0.0
        for a, b in zip(rows, rows[1:]):
            if b[0] != a[0] + 1:
                continue
            moved = math.hypot(b[2] - a[2], b[3] - a[3])
            dt = b[1] - a[1]
            sim = data[i].get(math.ceil(b[1] / tick - 1e-6) * tick)
            cruising = sim["CurrentSpeed"] if sim else 0
            # A commuter removed on arrival is in no snapshot for its last step.
            if sim is None:
                continue
            # Once arrived or idle, the renderer still rolls it into its parking spot.
            if sim["State"] != 1:
                if dt > 1e-6:
                    parking = max(parking, moved / dt)
            # A frame may take a little more than its share when the clock catches up.
            elif moved > max(cruising, 3) * speed_up / FPS * 1.6 + 0.15:
                jumps.append((b[0], round(moved, 2)))
            if cruising > 3 and moved < 1e-4 and b[1] < max(data[i]):
                frozen += 1
            hx, hy = a[2] - a[4], a[3] - a[5]
            if moved > 0.02 and (b[2] - a[2]) * hx + (b[3] - a[3]) * hy < -0.5 * moved * math.hypot(hx, hy):
                backwards += 1

        # The drawn distance over each whole tick, against the simulator's speed for that tick.
        per_tick = defaultdict(float)
        covered = defaultdict(float)
        for a, b in zip(rows, rows[1:]):
            if b[0] != a[0] + 1 or b[1] <= a[1]:
                continue
            moved = math.hypot(b[2] - a[2], b[3] - a[3])
            t = a[1]
            while t < b[1] - 1e-9:
                end = min((math.floor(t / tick + 1e-6) + 1) * tick, b[1])
                part = (end - t) / (b[1] - a[1])
                per_tick[math.ceil(end / tick - 1e-6) * tick] += moved * part
                covered[math.ceil(end / tick - 1e-6) * tick] += end - t
                t = end
        errors = []
        for t, metres in per_tick.items():
            sim = data[i].get(t)
            if sim and sim["State"] == 1 and covered[t] > tick * 0.99:
                errors.append((abs(metres / tick - sim["CurrentSpeed"]), t, metres / tick, sim["CurrentSpeed"]))

        line = f"  {'car' if kind == 'Vehicle' else 'person'} a{i}: {len(rows)} frames, jumps {len(jumps)}, "
        line += f"frames standing while the data moves {frozen}, moving backwards {backwards}"
        if errors:
            off = sorted(errors, reverse=True)
            within = sum(1 for e in errors if e[0] < 0.5)
            line += (f"; tick speed within 0.5 m/s of data for {within}/{len(errors)} ticks, "
                     f"worst {off[0][2]:.2f} drawn vs {off[0][3]:.2f} at t={off[0][1]:g}")
        # A vehicle is drawn in every frame from the first snapshot it is in to the last.
        if kind == "Vehicle":
            line += f", frames missing {rows[-1][0] - rows[0][0] + 1 - len(rows)}"
        if parking:
            # The speed over 0.3 s windows while it isn't travelling, and how fast that drops.
            speeds = [math.hypot(b[2] - a[2], b[3] - a[3]) / (b[1] - a[1])
                      for a, b in zip(rows, rows[9:]) if b[1] > a[1]
                      and (s := data[i].get(math.ceil(a[1] / tick - 1e-6) * tick)) and s["State"] != 1]
            braking = max((a - b) / 0.3 / speed_up for a, b in zip(speeds, speeds[9:])) if len(speeds) > 9 else 0
            line += f"; rolling to park at up to {parking:.1f} m/s, braking at up to {braking:.1f} m/s2"
        print(line)
        if jumps:
            print("      jumps (frame, metres):", jumps[:6])
        if trace == i:
            for t, metres in sorted(per_tick.items()):
                sim = data[i].get(t)
                print(f"      t={t:5.1f} drawn {metres / tick:6.2f} data {sim['CurrentSpeed'] if sim else float('nan'):6.2f}")

    drift(snapshots, data, poses, tick)

    print("\nOverlapping vehicles (drawn rectangles, deeper than 0.05 m):")
    frames = defaultdict(list)
    for i, rows in poses.items():
        for row in rows:
            if row[6] == "Vehicle":
                frames[row[0]].append((i, row))
    pairs = defaultdict(list)
    for frame, cars in frames.items():
        for n, (i, a) in enumerate(cars):
            for j, b in cars[n + 1:]:
                if math.hypot(a[2] - b[2], a[3] - b[3]) < length + 2:
                    depth = overlap(corners(a, length), corners(b, length))
                    if depth > 0.05:
                        pairs[tuple(sorted((i, j)))].append((frame, depth, a[2], a[3], a[1]))
    if not pairs:
        print("  none")
    inherent = data_overlaps(data, length)
    deep = [p for p, hits in pairs.items() if max(h[1] for h in hits) > 1]
    print(f"  {len(pairs)} pairs, {len(deep)} of them by over 1 m, of which {sum(p in inherent for p in deep)} also overlap "
          f"by over 1 m where the data has them, in their lanes ({len(inherent)} pairs do in all)")
    for pair, hits in sorted(pairs.items()):
        worst = max(hits, key=lambda h: h[1])
        print(f"  a{pair[0]} and a{pair[1]}: {len(hits)} frames, up to {worst[1]:.2f} m, "
              f"at ({worst[2]:.0f}, {worst[3]:.0f}) t={worst[4]:.1f}")


if __name__ == "__main__":
    main()

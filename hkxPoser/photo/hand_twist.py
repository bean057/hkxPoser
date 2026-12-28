"""Turn each hand about its own axis so the palm faces as in the photo.

`aim` sets where a hand points (wrist -> middle knuckle) but not its twist. This script applies
the edit list to the base, measures the line across the knuckles (index -> little finger base)
of each hand, compares it with the photo's (est_hands.json from kp2aim.py), and inserts or
updates a world `rotate` of the hand about its axis, right after that hand's `aim` (so the finger
aims that follow still point where the photo says). Repeats until both hands are within --tol.

Then the fingers: kp2aim.py stores each finger joint's direction in the photo's palm frame
(`fingers_palm`, already limited to 110 deg per joint, bad fingers left out). Once the hand is
turned, the Skyrim palm frame (hand -> Finger20 joint, Finger10 -> Finger40 joints) is measured
and the finger `aim` directions are rewritten from it, so the fingers sit on the palm as in the
photo even where the Skyrim hand points or turns a little differently (skip with --no-fingers).

usage: python hand_twist.py --cli hkxposer-cli.exe --base base.bin --edits 01_pose.json
                            --hands est_hands.json --work pose1.bin [--tol 3] [--iters 4]
                            [--no-fingers]
The edit list is rewritten in place; the work .bin is left with the final result.
"""
import argparse
import json
import math
import subprocess
import sys

import numpy as np


def unit(v):
    v = np.asarray(v, dtype=float)
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


def axis_angle(axis, deg):
    x, y, z = unit(axis)
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    C = 1 - c
    return np.array([[c + x * x * C, x * y * C - z * s, x * z * C + y * s],
                     [y * x * C + z * s, c + y * y * C, y * z * C - x * s],
                     [z * x * C - y * s, z * y * C + x * s, c + z * z * C]])


def euler_to_m(deg):
    """hkxposer-cli world rotate: X, then Y, then Z about fixed axes -> M = Rz Ry Rx"""
    a, b, g = (math.radians(v) for v in deg)
    Rx = np.array([[1, 0, 0], [0, math.cos(a), -math.sin(a)], [0, math.sin(a), math.cos(a)]])
    Ry = np.array([[math.cos(b), 0, math.sin(b)], [0, 1, 0], [-math.sin(b), 0, math.cos(b)]])
    Rz = np.array([[math.cos(g), -math.sin(g), 0], [math.sin(g), math.cos(g), 0], [0, 0, 1]])
    return Rz @ Ry @ Rx


def m_to_euler(M):
    b = -math.asin(max(-1.0, min(1.0, M[2, 0])))
    a = math.atan2(M[2, 1], M[2, 2])
    g = math.atan2(M[1, 0], M[0, 0])
    return [round(math.degrees(v), 2) for v in (a, b, g)]


def cli(exe, *args):
    r = subprocess.run([exe, *args], capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"hkxposer-cli {args[0]} failed: {r.stderr.strip() or r.stdout.strip()}")
    return r.stdout


def write_edits(path, ops):
    with open(path, "w", encoding="utf-8") as fo:
        fo.write('{"ops":[\n ' + ",\n ".join(json.dumps(o) for o in ops) + "\n]}\n")


def measure(exe, work, side):
    bones = [f"{side} Hand", f"{side} Finger10", f"{side} Finger20", f"{side} Finger40"]
    p = json.loads(cli(exe, "pose", work, "--frame", "0", "--set", ",".join(bones)))["bones"]
    pos = {}
    for name, v in p.items():
        for b in bones:
            if f"NPC {b} [" in name:
                pos[b] = np.array(v["p"], dtype=float)
    return pos[bones[0]], pos[bones[1]], pos[bones[2]], pos[bones[3]]


def palm_frame(axis, across):
    """rows x, y, z: y = hand axis, x = knuckle line (index -> little) perpendicular to it, z = x cross y
    (same frame as kp2aim.palm_frame)"""
    y = unit(axis)
    x = unit(across - y * (across @ y))
    return np.stack([x, y, np.cross(x, y)])


def signed_twist(axis, cur, tgt):
    a = unit(axis)
    c = unit(cur - a * (cur @ a))
    t = unit(tgt - a * (tgt @ a))
    return math.degrees(math.atan2(a @ np.cross(c, t), c @ t))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--cli", required=True)
    ap.add_argument("--base", required=True)
    ap.add_argument("--edits", required=True)
    ap.add_argument("--hands", required=True)
    ap.add_argument("--work", required=True)
    ap.add_argument("--tol", type=float, default=3.0)
    ap.add_argument("--iters", type=int, default=4)
    ap.add_argument("--sides", default="L,R")
    ap.add_argument("--no-fingers", action="store_true", help="leave the finger aims as they are")
    a = ap.parse_args()

    targets = json.load(open(a.hands, encoding="utf-8-sig"))
    ops = json.load(open(a.edits, encoding="utf-8-sig"))["ops"]
    report = {}
    for it in range(a.iters + 1):
        cli(a.cli, "apply", a.base, a.edits, "-o", a.work, "--force")
        todo = []
        for S in a.sides.split(","):
            hand, f10, f20, f40 = measure(a.cli, a.work, S)
            axis = f20 - hand
            tgt = np.array(targets[S]["across"], dtype=float)
            if np.linalg.norm(np.cross(unit(axis), unit(tgt))) < 0.3:
                report[S] = "skipped: knuckle line nearly along the hand axis"
                continue
            th = signed_twist(axis, f40 - f10, tgt)
            report[S] = {"residual_deg": round(th, 1), "rounds": it}
            if abs(th) > a.tol:
                todo.append((S, axis, th))
        if not todo or it == a.iters:
            break
        for S, axis, th in todo:
            i_aim = next(i for i, o in enumerate(ops) if o.get("op") == "aim" and o.get("bone") == f"{S} Hand")
            nxt = ops[i_aim + 1] if i_aim + 1 < len(ops) else None
            if nxt and nxt.get("op") == "rotate" and nxt.get("bone") == f"{S} Hand" and nxt.get("space") == "world":
                M = axis_angle(axis, th) @ euler_to_m(nxt["deg"])
                nxt["deg"] = m_to_euler(M)
            else:
                ops.insert(i_aim + 1, {"op": "rotate", "bone": f"{S} Hand",
                                       "deg": m_to_euler(axis_angle(axis, th)), "space": "world"})
        write_edits(a.edits, ops)
    # fingers: photo palm-frame directions laid on the Skyrim palm as it is now
    fingers = {}
    if not a.no_fingers:
        changed = False
        for S in a.sides.split(","):
            fp = targets[S].get("fingers_palm")
            if not fp:
                continue
            hand, f10, f20, f40 = measure(a.cli, a.work, S)
            R = palm_frame(f20 - hand, f40 - f10)
            turned = []
            for b, v in fp.items():
                i = next((k for k, o in enumerate(ops) if o.get("op") == "aim" and o.get("bone") == f"{S} {b}"), None)
                if i is None:
                    continue
                new = unit(R.T @ np.array(v, dtype=float))
                old = unit(ops[i]["dir"])
                turned.append(math.degrees(math.acos(max(-1.0, min(1.0, float(new @ old))))))
                ops[i]["dir"] = [round(float(x), 4) for x in new]
                changed = True
            if turned:
                fingers[S] = {"aims": len(turned), "max_change_deg": round(max(turned), 1)}
        if changed:
            write_edits(a.edits, ops)
            cli(a.cli, "apply", a.base, a.edits, "-o", a.work, "--force")
    twists = {o["bone"]: o["deg"] for o in ops if o.get("op") == "rotate" and o.get("bone", "").endswith("Hand")}
    print(json.dumps({"hands": report, "twist_ops": twists, "fingers_on_palm": fingers or "none",
                      "edits": a.edits, "work": a.work}))


if __name__ == "__main__":
    main()

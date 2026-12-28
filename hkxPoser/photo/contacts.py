"""Contact fixes after the auto draft: hands near the head, seat height, thighs on a chair seat,
feet and hands not under the floor. Each fix re-aims limbs with a two-bone IK, so it only changes
the `aim` directions already in the edit list (plus one COM `move` for the seat height).

1. Hand near the head (needs --contacts from kp2aim.py): the aim chain uses the photo's limb
   directions on Skyrim's arm lengths, so a hand that touches the face or hat in the photo can
   land at the chin or beside the head (ledge V-sign). If the photo's wrist, scaled to the Skyrim
   arm, is within --head-near units of the eyes, the wrist is moved to the same place relative to
   the eyes (NPCEyeBone) on the Skyrim body; between --head-near and --head-far the move fades out.
   Upper arm and forearm are solved by IK with the elbow bending as in the photo.
2. Seat height (seated reference): the pelvis is put at the lowest pelvis height of the reference
   animation (--seat-ref, default the base itself: the game's sitting animation it came from).
3. Thighs on a chair seat (reference = chair / stool: pelvis 25-60 up, feet on a floor): a thigh
   that points further down than the reference's thigh (minus --thigh-tol) is lifted to the
   reference's pitch, keeping its heading; the calf is then re-solved so the ankle stays at the
   height it had (feet on the floor stay on the floor). Throne draft: thighs 35 deg too low.
4. Floor: an ankle under the reference's lowest ankle is lifted (calf re-solved); a hand under
   --floor + --hand-floor is lifted to it by arm IK, keeping its x / y (pose151's hand on the
   ground). Ledge references (legs hanging below the seat) skip the ankles, and only hands over
   the seat (not in front of the knees) are lifted. Standing references only report a foot under
   the floor (the fix there is lifting the body, not bending the knee).
5. Feet down (--feet-down, needs --contacts): a foot that is on the floor in the photo but whose
   ankle ended up higher than --ankle is lowered to it: the calf is re-solved, and when the knee
   is too high for that the thigh is lowered too (both keep their heading).
6. --ground: move the whole body so its lowest support (ankles, or knees and ankles when kneeling)
   is at floor height. For standing and kneeling, where the base's pelvis height does not fit.

usage: python contacts.py --cli hkxposer-cli.exe --base base.bin --edits 01_pose.json
                          --work pose1.bin [--contacts est_contacts.json] [--seat-ref anim.hkx]
                          [--head-near 22] [--head-far 34] [--hand-floor 2] [--thigh-tol 5]
                          [--ankle Z] [--feet-down] [--ground] [--no-head] [--no-seat] [--no-floor]
Rewrites the edit list in place, leaves the work .bin with the result, prints a JSON report.
"""
import argparse
import json
import math
import os
import subprocess
import sys
import tempfile

import numpy as np

SIDES = ("L", "R")


def unit(v):
    v = np.asarray(v, dtype=float)
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


def cli(exe, *args):
    r = subprocess.run([exe, *args], capture_output=True, text=True, encoding="utf-8")
    if r.returncode != 0:
        sys.exit(f"hkxposer-cli {args[0]} failed: {r.stderr.strip() or r.stdout.strip()}")
    return r.stdout


def write_edits(path, ops):
    with open(path, "w", encoding="utf-8") as fo:
        fo.write('{"ops":[\n ' + ",\n ".join(json.dumps(o) for o in ops) + "\n]}\n")


def pick(bones, short):
    """position of a bone from `pose` / `export` output, by short name"""
    for k, v in bones.items():
        if k == short or k.startswith(f"NPC {short} ["):
            return np.array(v["p"], dtype=float)
    raise KeyError(short)


BODY = ["COM", "Pelvis", "NPCEyeBone"] + [f"{s} {b}" for s in SIDES for b in
                                          ("Thigh", "Calf", "Foot", "UpperArm", "Forearm", "Hand")]


def read_pose(exe, path):
    b = json.loads(cli(exe, "pose", path, "--frame", "0", "--set", ",".join(BODY)))["bones"]
    return {n: pick(b, n) for n in BODY}


def read_ref(exe, path):
    fd, tmp = tempfile.mkstemp(suffix=".json")
    os.close(fd)
    try:
        cli(exe, "export", path, "--step", "1", "--set", ",".join(BODY), "-o", tmp)
        poses = json.load(open(tmp, encoding="utf-8"))["poses"]
    finally:
        os.remove(tmp)
    return [{n: pick(p["bones"], n) for n in BODY} for p in poses]


def pitch_deg(v):
    return math.degrees(math.atan2(v[2], math.hypot(v[0], v[1])))


def two_bone(root, l1, l2, target, pole):
    """directions of the two bones so the chain root -> mid -> end reaches `target` (or as far as it
    can), bending toward `pole`. Returns (dir1, dir2, end point, reached)."""
    to = target - root
    d = np.linalg.norm(to)
    u = unit(to)
    reached = abs(l1 - l2) + 1e-3 <= d <= l1 + l2 - 1e-3
    d = min(max(d, abs(l1 - l2) + 1e-3), l1 + l2 - 1e-3)
    p = pole - u * (pole @ u)
    if np.linalg.norm(p) < 1e-6:  # pole along the line: any perpendicular
        p = np.cross(u, [0, 0, 1]) if abs(u[2]) < 0.9 else np.cross(u, [1, 0, 0])
    p = unit(p)
    a = (l1 * l1 + d * d - l2 * l2) / (2 * d)
    h = math.sqrt(max(l1 * l1 - a * a, 0.0))
    mid = root + u * a + p * h
    end = root + u * d
    return unit(mid - root), unit(end - mid), end, reached


def calf_to_height(knee, lc, z, heading):
    """calf direction from the knee so the ankle is at height z, keeping the horizontal heading"""
    dz = max(-lc, min(lc, z - knee[2]))
    r = math.sqrt(max(lc * lc - dz * dz, 0.0))
    h = np.array([heading[0], heading[1], 0.0])
    h = unit(h) if np.linalg.norm(h) > 1e-6 else np.array([0.0, 1.0, 0.0])
    return unit(np.array([h[0] * r, h[1] * r, dz]))


def find_aim(ops, bone):
    for i, o in enumerate(ops):
        if o.get("op") == "aim" and o.get("bone") == bone:
            return i
    return None


def set_aim(ops, bone, d, report):
    d = [round(float(x), 4) for x in d]
    i = find_aim(ops, bone)
    if i is None:  # not in the list: add it at the end (children keep their world direction only
        ops.append({"op": "aim", "bone": bone, "dir": d})  # if they are aimed again after it)
        report.setdefault("warnings", []).append(f"no aim op for {bone}: appended at the end")
    else:
        ops[i]["dir"] = d


def seat_kind(ref):
    pel = min(p["Pelvis"][2] for p in ref)
    ank = min(min(p["L Foot"][2], p["R Foot"][2]) for p in ref)
    if ank < -5:
        return "ledge"  # legs hang below the seat (root on the seat)
    if pel >= 60:
        return "standing"
    if pel >= 25:
        return "chair"
    return "floor"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--cli", required=True)
    ap.add_argument("--base", required=True)
    ap.add_argument("--edits", required=True)
    ap.add_argument("--work", required=True)
    ap.add_argument("--contacts", help="est_contacts.json from kp2aim.py (hand near the head, feet on the floor)")
    ap.add_argument("--seat-ref", help="game animation that gives seat / floor heights (default: the base)")
    ap.add_argument("--head-near", type=float, default=22.0)
    ap.add_argument("--head-far", type=float, default=34.0)
    ap.add_argument("--floor", type=float, default=0.0, help="floor height (character root = 0)")
    ap.add_argument("--hand-floor", type=float, default=2.0,
                    help="lowest hand-joint height above the floor (idlesit_crosslegged: 2.3)")
    ap.add_argument("--thigh-tol", type=float, default=5.0)
    ap.add_argument("--ankle", type=float, help="ankle height on the floor (default: the reference's lowest)")
    ap.add_argument("--knee", type=float, default=4.5, help="--ground: lowest knee-joint height")
    ap.add_argument("--feet-down", action="store_true", help="lower feet that are on the floor in the photo")
    ap.add_argument("--ground", action="store_true", help="move the body so its lowest ankle / knee is on the floor")
    ap.add_argument("--no-head", action="store_true")
    ap.add_argument("--no-seat", action="store_true", help="skip seat height and thigh rules")
    ap.add_argument("--no-floor", action="store_true", help="skip the feet / hands floor rules")
    a = ap.parse_args()

    ops = json.load(open(a.edits, encoding="utf-8-sig"))["ops"]
    report = {"edits": a.edits, "work": a.work}

    cli(a.cli, "apply", a.base, a.edits, "-o", a.work, "--force")
    P = read_pose(a.cli, a.work)
    ref = read_ref(a.cli, a.seat_ref or a.base)
    kind = seat_kind(ref)
    report["seat_ref"] = {"file": os.path.basename(a.seat_ref or a.base), "kind": kind}
    photo = json.load(open(a.contacts, encoding="utf-8-sig")) if a.contacts else {}

    def move_body(dz):
        i0 = 1 if ops and ops[0].get("op") == "rotate" and ops[0].get("bone") == "COM" else 0
        o = ops[i0] if i0 < len(ops) else {}
        if o.get("op") == "move" and o.get("bone") == "COM" and o.get("space") == "world":
            o["by"] = [o["by"][0], o["by"][1], round(o["by"][2] + dz, 2)]
        else:
            ops.insert(i0, {"op": "move", "bone": "COM", "by": [0, 0, round(dz, 2)], "space": "world"})
        for n in P:
            P[n] = P[n] + np.array([0, 0, dz])

    # ---- 2. seat height: pelvis at the reference's lowest pelvis ----
    if not a.no_seat and kind in ("chair", "floor", "ledge"):
        want = min(p["Pelvis"][2] for p in ref)
        dz = want - P["Pelvis"][2]
        if abs(dz) > 0.5:
            move_body(dz)
        report["pelvis_z"] = {"ref_lowest": round(want, 1), "moved_by": round(dz, 1) if abs(dz) > 0.5 else 0}

    ref_ank = min(min(p["L Foot"][2], p["R Foot"][2]) for p in ref)
    floor_ank = a.ankle if a.ankle is not None else ref_ank
    lift_ank = min(ref_ank, floor_ank)  # feet folded under the body may lie lower than a standing foot
    if a.ground:
        dz = max([floor_ank - P[f"{S} Foot"][2] for S in SIDES] + [a.knee - P[f"{S} Calf"][2] for S in SIDES])
        move_body(dz)
        report["grounded_by"] = round(float(dz), 1)

    targets = {}  # what each fix aimed for, checked after the final apply

    # ---- 1. hand near the head ----
    if not a.no_head and a.contacts:
        C = photo["hands"]
        game_arm = {S: np.linalg.norm(P[f"{S} Forearm"] - P[f"{S} UpperArm"]) +
                    np.linalg.norm(P[f"{S} Hand"] - P[f"{S} Forearm"]) for S in SIDES}
        scale = np.mean([game_arm[S] / C[S]["arm_len"] for S in SIDES])
        heads = {}
        for S in SIDES:
            off = np.array(C[S]["wrist_from_eyes"]) * scale
            dist = float(np.linalg.norm(off))
            now = float(np.linalg.norm(P[f"{S} Hand"] - P["NPCEyeBone"]))
            w = 1.0 if dist <= a.head_near else max(0.0, (a.head_far - dist) / (a.head_far - a.head_near))
            info = {"photo_dist": round(dist, 1), "draft_dist": round(now, 1), "weight": round(w, 2)}
            if w > 0:
                goal = P["NPCEyeBone"] + off
                tgt = P[f"{S} Hand"] * (1 - w) + goal * w
                sh, el = P[f"{S} UpperArm"], P[f"{S} Forearm"]
                l1, l2 = np.linalg.norm(el - sh), np.linalg.norm(P[f"{S} Hand"] - el)
                if C[S].get("elbow_bend_m", 0) > 0.03:
                    pole = np.array(C[S]["elbow_bend"])
                else:
                    pole = el - sh
                d1, d2, end, ok = two_bone(sh, l1, l2, tgt, pole)
                set_aim(ops, f"{S} UpperArm", d1, report)
                set_aim(ops, f"{S} Forearm", d2, report)
                info["moved"] = round(float(np.linalg.norm(end - P[f"{S} Hand"])), 1)
                if not ok:
                    info["note"] = "out of reach: arm stretched toward it"
                P[f"{S} Forearm"] = sh + d1 * l1
                P[f"{S} Hand"] = end
                targets[f"{S} Hand"] = end
            heads[S] = info
        report["hand_near_head"] = {"scale_units_per_m": round(float(scale), 1), **heads}

    # ---- 3. thighs on a chair seat ----
    if not a.no_seat and kind == "chair":
        legs = {}
        for S in SIDES:
            ref_pitch = min(pitch_deg(p[f"{S} Calf"] - p[f"{S} Thigh"]) for p in ref)
            hip, knee, ank = P[f"{S} Thigh"], P[f"{S} Calf"], P[f"{S} Foot"]
            cur = pitch_deg(knee - hip)
            info = {"draft_pitch": round(cur, 1), "ref_pitch": round(ref_pitch, 1)}
            if cur < ref_pitch - a.thigh_tol:
                lt, lc = np.linalg.norm(knee - hip), np.linalg.norm(ank - knee)
                hd = knee - hip
                h = unit([hd[0], hd[1], 0]) if math.hypot(hd[0], hd[1]) > 1e-3 else np.array([0, 1.0, 0])
                p = math.radians(ref_pitch)
                tdir = unit(np.array([h[0] * math.cos(p), h[1] * math.cos(p), math.sin(p)]))
                new_knee = hip + tdir * lt
                cdir = calf_to_height(new_knee, lc, max(ank[2], floor_ank), ank - knee)
                set_aim(ops, f"{S} Thigh", tdir, report)
                set_aim(ops, f"{S} Calf", cdir, report)
                P[f"{S} Calf"], P[f"{S} Foot"] = new_knee, new_knee + cdir * lc
                targets[f"{S} Foot"] = P[f"{S} Foot"]
                info["lifted_to"] = round(ref_pitch, 1)
                info["knee_z"] = [round(float(knee[2]), 1), round(float(new_knee[2]), 1)]
            legs[S] = info
        report["thighs"] = legs

    # ---- 4. floor: ankles and hands ----
    if not a.no_floor:
        fl = {}
        if a.ground:
            pass  # the body already rests on its lowest ankle / knee
        elif kind == "standing":  # a standing leg is straight: bending the knee is not the fix
            low = min(P["L Foot"][2], P["R Foot"][2])
            if low < floor_ank - 0.5:
                fl["standing"] = (f"lowest ankle z {low:.1f} < reference {floor_ank:.1f}: left as it "
                                  f"is; lift the body with a COM move of +{floor_ank - low:.1f} if needed")
        elif kind != "ledge":
            for S in SIDES:
                knee, ank = P[f"{S} Calf"], P[f"{S} Foot"]
                if ank[2] < lift_ank - 0.5:
                    lc = np.linalg.norm(ank - knee)
                    cdir = calf_to_height(knee, lc, lift_ank, ank - knee)
                    set_aim(ops, f"{S} Calf", cdir, report)
                    P[f"{S} Foot"] = knee + cdir * lc
                    targets[f"{S} Foot"] = P[f"{S} Foot"]
                    fl[f"{S} ankle"] = {"z": [round(float(ank[2]), 1), round(float(P[f'{S} Foot'][2]), 1)]}
        if a.feet_down and kind != "ledge":
            for S in SIDES:
                hip, knee, ank = P[f"{S} Thigh"], P[f"{S} Calf"], P[f"{S} Foot"]
                if not photo.get("feet", {}).get(S, {}).get("on_floor") or ank[2] < floor_ank + 1.0:
                    continue
                lt, lc, heading = np.linalg.norm(knee - hip), np.linalg.norm(ank - knee), ank - knee
                top = floor_ank + 0.95 * lc  # highest knee from which the ankle still reaches the floor
                if knee[2] > top:
                    tdir = calf_to_height(hip, lt, top, knee - hip)
                    set_aim(ops, f"{S} Thigh", tdir, report)
                    knee = P[f"{S} Calf"] = hip + tdir * lt
                cdir = calf_to_height(knee, lc, floor_ank, heading)
                set_aim(ops, f"{S} Calf", cdir, report)
                P[f"{S} Foot"] = targets[f"{S} Foot"] = knee + cdir * lc
                fl[f"{S} foot down"] = {"z": [round(float(ank[2]), 1), round(float(P[f'{S} Foot'][2]), 1)]}
        hand_min = a.floor + a.hand_floor
        knee_y = max(P["L Calf"][1], P["R Calf"][1])
        for S in SIDES:
            hand = P[f"{S} Hand"]
            if hand[2] >= hand_min:
                continue
            if kind == "ledge" and hand[1] > knee_y:
                fl[f"{S} hand"] = "under the seat but in front of the knees: left (hanging over the edge)"
                continue
            sh, el = P[f"{S} UpperArm"], P[f"{S} Forearm"]
            l1, l2 = np.linalg.norm(el - sh), np.linalg.norm(hand - el)
            tgt = np.array([hand[0], hand[1], hand_min])
            d1, d2, end, ok = two_bone(sh, l1, l2, tgt, el - sh)
            set_aim(ops, f"{S} UpperArm", d1, report)
            set_aim(ops, f"{S} Forearm", d2, report)
            P[f"{S} Hand"] = end
            targets[f"{S} Hand"] = end
            fl[f"{S} hand"] = {"z": [round(float(hand[2]), 1), round(float(end[2]), 1)],
                               **({} if ok else {"note": "out of reach"})}
        report["floor"] = fl or "nothing under the floor"

    write_edits(a.edits, ops)
    cli(a.cli, "apply", a.base, a.edits, "-o", a.work, "--force")
    if targets:
        Q = read_pose(a.cli, a.work)
        report["check_err_units"] = {n: round(float(np.linalg.norm(Q[n] - t)), 2) for n, t in targets.items()}
    print(json.dumps(report, ensure_ascii=False))


if __name__ == "__main__":
    main()

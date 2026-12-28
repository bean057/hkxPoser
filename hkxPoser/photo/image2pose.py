"""Photo -> Skyrim pose: runs every step and leaves a static animation (.bin).

hkxposer-cli `image-pose` and the editor's Pose > Pose from Image start this script with the
SAM 3D Body environment's python. Steps: estimate.py (photo -> 3D keypoints), base pose from a
vanilla animation, kp2aim.py (keypoints -> aim edits), contacts.py (seat, floor, hand near the
head), hand_twist.py (palms and fingers).

usage: python image2pose.py photo.jpg --cli hkxposer-cli.exe --bases DIR --work DIR
         [--bbox x0,y0,x1,y1] [--pose auto|standing|kneeling|chair|ledge|floor|lying|prone]
         [--base anim.hkx [--base-frame N]] [--length 30] [--roll D] [--pitch D] [--no-fingers]
         [--env DIR]
Progress goes to stdout as "STEP n/5 text"; the last line is "RESULT {json}". Files in --work:
pose.bin (the result), pose.json (edit list on base.bin), base.bin, est_kp2d.png (check picture).
"""
import argparse
import json
import math
import os
import shutil
import subprocess
import sys

import numpy as np

import kp2aim

HERE = os.path.dirname(os.path.abspath(__file__))

# base animation, extra arguments for contacts.py. Every limb is re-aimed, so the base mostly
# decides how the pelvis is turned and how high it sits.
POSES = {
    "standing": ("mt_idle", ["--ground", "--no-seat"]),
    "kneeling": ("mt_idle", ["--ground", "--no-seat", "--ankle", "4"]),
    "chair": ("animobjectchairdrinkingidlebase", ["--feet-down"]),
    "ledge": ("idlesitledge", []),
    "floor": ("idlesit_crosslegged", ["--feet-down", "--ankle", "6"]),
    "lying": ("idlelaydown", ["--feet-down", "--ankle", "6"]),
    "prone": ("bedroll_frontsleep", ["--feet-down", "--ankle", "6"]),
}
LYING_CONTACTS = ["left-hip", "right-hip", "left-shoulder", "right-shoulder", "left-heel", "right-heel"]
FLOOR_CONTACTS = ["left-hip", "right-hip", "left-heel", "right-heel"]


def step(n, text):
    print(f"STEP {n}/5 {text}", flush=True)


def run(args, what):
    env = dict(os.environ, PYTHONUTF8="1")
    r = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace", env=env)
    if r.returncode != 0:
        lines = [x for x in (r.stderr.strip() or r.stdout.strip()).splitlines() if x.strip()]
        sys.exit(f"{what} failed: " + "\n".join(lines[-6:]))
    return r.stdout


def script(name, *args):
    return run([sys.executable, os.path.join(HERE, name), *map(str, args)], name)


def last_json(text):
    """the JSON object that ends the output (libraries may print lines before it)"""
    lines = text.splitlines()
    for i in range(len(lines) - 1, -1, -1):
        if lines[i].startswith("{"):
            try:
                return json.loads("\n".join(lines[i:]))
            except ValueError:
                continue
    raise ValueError("no JSON in the output")


def angle(a, b):
    return math.degrees(math.acos(max(-1.0, min(1.0, float(kp2aim.unit(a) @ kp2aim.unit(b))))))


def classify(K):
    """pose type from the keypoints (camera coordinates, metres) + the numbers it was decided on.
    A photo does not show which way gravity pulls, so this is a guess from how the body is bent;
    --pose overrides it."""
    hips = (K["left-hip"] + K["right-hip"]) / 2
    torso = K["neck"] - hips
    sides = ("left", "right")
    hip = [angle(torso, K[f"{s}-knee"] - K[f"{s}-hip"]) for s in sides]
    knee = [angle(K[f"{s}-hip"] - K[f"{s}-knee"], K[f"{s}-ankle"] - K[f"{s}-knee"]) for s in sides]
    why = {"hip_angles": [round(v) for v in hip], "knee_angles": [round(v) for v in knee]}

    # lying: hips, shoulders and heels in one plane that is not upright, legs straight or heels pulled in
    up, rms, _ = kp2aim.contact_plane(K, LYING_CONTACTS, np.array([0.0, -1.0, -1.0]))
    why["body_plane"] = {"rms_m": round(rms, 3), "level": round(abs(float(up[1])), 2)}
    if abs(up[1]) > 0.4 and (rms < 0.09 and max(knee) < 80 or rms < 0.075 and min(hip) > 145):
        fwd = np.cross(up, K["right-hip"] - K["left-hip"])
        return ("prone" if fwd @ torso > 0 else "lying"), why

    if min(hip) > 145 and sum(knee) / 2 > 140:
        return "standing", why

    up, _ = kp2aim.floor_up(K)
    z = {n: float(v @ up) for n, v in K.items()}
    foot = min(z[f"{s}-{p}"] for s in sides for p in ("heel", "big-toe-tip", "small-toe-tip"))
    knee_z = min(z["left-knee"], z["right-knee"])
    hip_h = float(hips @ up) - min(foot, knee_z)
    shin = max(abs(z[f"{s}-knee"] - z[f"{s}-ankle"]) for s in sides)
    why.update(hip_height_m=round(hip_h, 2), shin_rise_m=round(shin, 2))
    if shin < 0.2 and knee_z - foot < 0.12 and 0.15 < hip_h < 0.65:
        return "kneeling", why

    # on the floor: seen from the plane through hips and heels, the knees and the torso are above it
    up, _, _ = kp2aim.contact_plane(K, FLOOR_CONTACTS, torso)
    c = np.mean([K[n] for n in FLOOR_CONTACTS], axis=0)
    above = [float((K[f"{s}-knee"] - c) @ up) for s in sides]
    feet = sum(angle(torso, K[f"{s}-heel"] - hips) for s in sides) / 2
    tilt = angle(up, np.array([0.0, -1.0, 0.0]))
    why["hip_heel_plane"] = {"knees_above_m": [round(v, 2) for v in above], "torso_to_feet_deg": round(feet),
                             "from_camera_up_deg": round(tilt)}
    if min(above) > 0.03 and feet < 135 and tilt < 65:
        return "floor", why
    if max(hip) > 150 and hip_h > 0.65:
        return "standing", why
    return "chair", why


def make_base(cli, source, frame, length, out):
    """static animation of `length` frames from one frame of `source`; returns its facing yaw"""
    n = json.loads(run([cli, "info", source], "reading the base animation"))["frames"]
    if not 0 <= frame < n:
        sys.exit(f"--base-frame {frame} is outside 0..{n - 1}")
    ops = [{"op": "copy_pose", "from": frame, "to": "all"}]
    if n > length:
        ops.append({"op": "delete", "frames": f"{length}-end"})
    while n < length:
        k = min(length - n, n)
        ops.append({"op": "insert", "after": -1, "frames": f"0-{k - 1}"})
        n += k
    ops.append({"op": "duration", "fps": 30})
    edits = os.path.splitext(out)[0] + ".json"
    with open(edits, "w", encoding="utf-8") as f:
        json.dump({"ops": ops}, f)
    run([cli, "apply", source, edits, "-o", out, "--force"], "making the base pose")
    return json.loads(run([cli, "pose", out, "--frame", "0"], "reading the base pose"))["summary"]["facing_yaw_deg"]


def hands_on_floor(cli, base, edits, work):
    """last edit: hands whose fingers go through the floor are laid flat on it (finger_floor)"""
    text = open(edits, encoding="utf-8").read()
    ops = json.loads(text)["ops"] + [{"op": "finger_floor"}]
    with open(edits, "w", encoding="utf-8") as fo:
        fo.write('{"ops":[\n ' + ",\n ".join(json.dumps(o) for o in ops) + "\n]}\n")
    done = json.loads(run([cli, "apply", base, edits, "-o", work, "--force"], "hkxposer-cli apply"))["done"][-1]
    return {s: {k: v for k, v in done[s].items() if k != "frames_changed"} for s in "LR" if done[s]["frames_changed"]}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("image")
    ap.add_argument("--cli", required=True)
    ap.add_argument("--bases", required=True, help="folder with the vanilla sample animations")
    ap.add_argument("--work", required=True)
    ap.add_argument("--env", required=True)
    ap.add_argument("--bbox")
    ap.add_argument("--keypoints", help="est.json of an earlier run: skip the estimation")
    ap.add_argument("--pose", choices=["auto", *POSES], default="auto")
    ap.add_argument("--base")
    ap.add_argument("--base-frame", type=int, default=0)
    ap.add_argument("--length", type=int, default=30)
    ap.add_argument("--roll", type=float)
    ap.add_argument("--pitch", type=float)
    ap.add_argument("--no-fingers", action="store_true")
    a = ap.parse_args()
    if a.length < 2:
        sys.exit("--length must be at least 2")

    def w(name):
        return os.path.join(a.work, name)

    if a.keypoints:  # estimated earlier: only the later steps
        step(1, "Using the keypoints of " + a.keypoints)
        if os.path.abspath(a.keypoints) != os.path.abspath(w("est.json")):
            shutil.copyfile(a.keypoints, w("est.json"))
    else:
        step(1, "Finding the body in the photo (loading the model takes a moment)")
        script("estimate.py", a.image, "-o", w("est"), "--env", a.env, *([f"--bbox={a.bbox}"] if a.bbox else []))
    est = json.load(open(w("est.json"), encoding="utf-8"))
    K = {k: np.array(v, dtype=float) for k, v in est["keypoints_3d"].items()}

    guess, why = classify(K)
    pose = guess if a.pose == "auto" else a.pose
    base_name, extra = POSES[pose]
    source = a.base or os.path.join(a.bases, base_name + ".hkx")
    if not os.path.isfile(source):
        sys.exit(f"base animation not found: {source} (a vanilla Skyrim SE animation; "
                 "put it there or give another one with --base)")

    step(2, f"Base pose: {pose} ({os.path.basename(source)})")
    yaw = make_base(a.cli, source, a.base_frame, a.length, w("base.bin"))

    step(3, "Limb directions")
    args = [w("est.json"), "-o", w("pose.json"), f"--base-yaw={yaw}"]
    if a.roll is not None or a.pitch is not None:
        args += [f"--roll={a.roll or 0}", f"--pitch={a.pitch or 0}"]
    elif pose in ("lying", "prone"):
        args += ["--up-contacts", ",".join(LYING_CONTACTS)]
    elif pose == "floor":
        args += ["--up-contacts", ",".join(FLOOR_CONTACTS), "--up-torso"]
    else:
        args += ["--up", "floor"]
    if a.no_fingers:
        args.append("--no-fingers")
    summary = last_json(script("kp2aim.py", *args))

    common = ["--cli", a.cli, "--base", w("base.bin"), "--edits", w("pose.json"), "--work", w("pose.bin")]
    step(4, "Contacts: seat, floor, hands near the head")
    contacts = last_json(script("contacts.py", *common, "--contacts", w("est_contacts.json"), *extra))
    step(5, "Palms and fingers")
    script("hand_twist.py", *common, "--hands", w("est_hands.json"), *(["--no-fingers"] if a.no_fingers else []))
    hands = {}
    if pose != "ledge":  # there the root is on the seat and hands may hang lower
        hands = hands_on_floor(a.cli, w("base.bin"), w("pose.json"), w("pose.bin"))

    print("RESULT " + json.dumps({
        "pose": pose, "pose_guess": guess, "decided_on": why, "base": os.path.basename(source),
        "bbox": [round(v) for v in est["bbox"]] if len(np.shape(est["bbox"])) == 1 else est["bbox"],
        "view_deg": summary["render_view_deg"], "camera_elevation_deg": summary["camera_elevation_deg"],
        "floor": contacts.get("floor"), "fingers_raised": hands, "warnings": contacts.get("warnings", []),
    }), flush=True)


if __name__ == "__main__":
    main()

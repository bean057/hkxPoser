"""3D body keypoints (estimate.py output) -> hkxposer-cli edit list of `aim` ops.

Directions are expressed in Skyrim character space (+X = character's right, +Y = forward,
+Z = up). The character frame is built from the hips (left->right) and an "up" direction,
which by default is the camera's up (-y), corrected by --roll / --pitch when the photo is
tilted.

usage: python kp2aim.py est.json -o 01_pose.json [--base-yaw 9.9] [--roll 0] [--pitch 0]
                        [--up camera|torso|floor] [--no-fingers] [--plot est_char.png]
                        [--hands-out est_hands.json] [--contacts-out est_contacts.json]
Prints a summary (camera view angle for render comparison, head roll, spine lean).

--up floor: estimate the photo's tilt from the floor: a flat plane under the body that heels,
toe tips, knees and wrists rest on or stay above; "up" is its normal (see floor_up). Feet spread
both ways -> roll + pitch; only a line on the floor (high heels: toes only) -> the tilt across
that line; the level camera wins when no tilted floor fits better. Summary: up_plane.

Fingers: each joint's direction is checked in the palm frame of the photo: a finger whose first
segment points more than --finger-max-off (90) degrees away from the hand axis is a bad estimate
and left out (the base pose keeps it), and every joint bends at most --finger-max-bend (110)
degrees from the segment before it. The directions in palm coordinates go to the hands file;
hand_twist.py lays them on the Skyrim palm after it has turned the hand.

The contacts file holds, per hand, the wrist's offset from the eyes and the elbow's bend
direction in character space (metres), for contacts.py (hand near the head -> same place
relative to the head on the Skyrim body).
"""
import argparse
import json
import math

import numpy as np


def unit(v):
    v = np.asarray(v, dtype=float)
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


def rot_x(deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])


def rot_z(deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


def axis_angle(axis, deg):
    x, y, z = unit(axis)
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    C = 1 - c
    return np.array([[c + x * x * C, x * y * C - z * s, x * z * C + y * s],
                     [y * x * C + z * s, c + y * y * C, y * z * C - x * s],
                     [z * x * C - y * s, z * y * C + x * s, c + z * z * C]])


def euler_xyz(M):
    """Euler degrees for hkxposer-cli's world rotate (X, then Y, then Z about fixed axes: M = Rz Ry Rx)"""
    b = -math.asin(max(-1.0, min(1.0, M[2, 0])))
    return [round(math.degrees(v), 2) for v in (math.atan2(M[2, 1], M[2, 2]), b, math.atan2(M[1, 0], M[0, 0]))]


# Neck and head. Aiming them (neck -> ears, face direction) does not work: the joints of the photo's
# body model and of Skyrim lie differently at rest (that alone tips the head ~20 deg), and an aim
# keeps whatever twist the base pose has. So the head's rotation from the chest is measured against
# the body model's own rest pose and laid on Skyrim's reference pose, half on each joint.
FACE_REST_PITCH = -3.3   # ears -> nose at rest in the photo's body model (deg above horizontal)
CHEST_REST_PITCH = -7.6  # Spine2 -> Neck leans forward this much in Skyrim's reference pose, and the
                         # spine aims take that lean out: the neck puts it back, or the face looks up
NECK_REST_PITCH = -10.9  # tilt of the Neck bone's axes in the reference pose (the Head bone has none)
HEAD_LIMITS = (55.0, 40.0, 70.0)  # nod, tilt to the side, turn: chest -> head, both joints together


def rot_vec(M):
    """rotation vector (degrees) of a rotation matrix"""
    c = max(-1.0, min(1.0, (np.trace(M) - 1) / 2))
    v = np.array([M[2, 1] - M[1, 2], M[0, 2] - M[2, 0], M[1, 0] - M[0, 1]])
    n = np.linalg.norm(v)
    return v / n * math.degrees(math.acos(c)) if n > 1e-9 else np.zeros(3)


def frame(right, up):
    """columns right, forward, up (up exact, right made perpendicular to it)"""
    z = unit(up)
    x = unit(right - z * (right @ z))
    return np.stack([x, np.cross(z, x), z], axis=1)


def neck_head(K, roll=True):
    """(rotation vector chest -> head on the Skyrim body, limited; the same in the photo, unlimited).
    x = nod (+ back), y = tilt (+ top of the head toward the R shoulder), z = turn (+ to the left)"""
    hip = (K["left-hip"] + K["right-hip"]) / 2
    ear = (K["left-ear"] + K["right-ear"]) / 2
    chest = frame(K["right-shoulder"] - K["left-shoulder"], K["neck"] - hip)
    ears = K["right-ear"] - K["left-ear"]
    head = frame(ears, np.cross(ears, K["nose"] - ear)) @ rot_x(-FACE_REST_PITCH)
    D = chest.T @ head
    v = rot_vec(rot_x(CHEST_REST_PITCH) @ D)
    if not roll:
        v[1] = 0.0
    lim = np.array(HEAD_LIMITS)
    return np.clip(v, -lim, lim), rot_vec(D)


FINGERS = {"thumb": 0, "index": 1, "middle": 2, "ring": 3, "pinky": 4}

def palm_frame(axis, across):
    """rows x, y, z of the palm frame: y = hand axis (wrist -> middle knuckle), x = the knuckle line
    (index -> little finger) made perpendicular to it, z = x cross y. palm coords = R @ v"""
    y = unit(axis)
    x = unit(across - y * (across @ y))
    return np.stack([x, y, np.cross(x, y)])


def limit_bend(parent, child, max_deg):
    """child direction turned back toward parent so the angle between them is at most max_deg"""
    p, c = unit(parent), unit(child)
    ang = math.degrees(math.acos(max(-1.0, min(1.0, p @ c))))
    if ang <= max_deg:
        return c, None
    q = c - p * (p @ c)
    if np.linalg.norm(q) < 1e-9:  # straight back: no plane to bend in, leave it
        return c, None
    q = unit(q)
    t = math.radians(max_deg)
    return unit(p * math.cos(t) + q * math.sin(t)), round(ang, 1)


def finger_dirs(K, s, max_bend=110.0, max_off=90.0):
    """aim directions (camera coords) of Fx0 / Fx1 for one hand, checked in the palm frame:
    a finger whose first segment points more than max_off degrees away from the hand axis is a
    bad estimate and dropped (the base pose keeps it); each joint bends at most max_bend degrees
    from the segment before it (hand axis -> Fx0 -> Fx1)."""
    axis = K[f"{s}-middle-third-joint"] - K[f"{s}-wrist"]
    R = palm_frame(axis, K[f"{s}-pinky-third-joint"] - K[f"{s}-index-third-joint"])
    out, dropped, clamped = {}, {}, {}
    for fname, n in FINGERS.items():
        j3, j2, j1 = (K[f"{s}-{fname}-{x}-joint"] for x in ("third", "second", "first"))
        f0, f1 = unit(j2 - j3), unit(j1 - j2)
        off = math.degrees(math.acos(max(-1.0, min(1.0, f0 @ unit(axis)))))
        if off > max_off:
            dropped[fname] = round(off, 1)
            continue
        f0, c0 = limit_bend(axis, f0, max_bend)
        f1, c1 = limit_bend(f0, f1, max_bend)
        out[f"Finger{n}0"], out[f"Finger{n}1"] = f0, f1
        for b, c in ((f"Finger{n}0", c0), (f"Finger{n}1", c1)):
            if c is not None:
                clamped[b] = c
    return {"dirs": out, "palm": R, "dropped_deg": dropped, "clamped_from_deg": clamped}


FLOOR_POINTS = ["left-heel", "right-heel", "left-big-toe-tip", "right-big-toe-tip",
                "left-small-toe-tip", "right-small-toe-tip", "left-knee", "right-knee",
                "left-wrist", "right-wrist"]


def roll_pitch(up):
    """camera roll / pitch (as --roll / --pitch) that turn the camera's up into `up`"""
    return (round(math.degrees(math.asin(max(-1.0, min(1.0, up[0])))), 1),
            round(math.degrees(math.atan2(up[2], -up[1])), 1))


def _extent(Q):
    c = Q.mean(axis=0)
    _, _, vt = np.linalg.svd(Q - c)
    proj = (Q - c) @ vt.T
    return proj.max(axis=0) - proj.min(axis=0), vt


def floor_up(K, band=0.03, max_tilt=25.0, tilt_per_point=6.0):
    """'up' = normal of the floor the person stands / sits on (camera coords), with a report.

    The floor is a plane under the body: every candidate keypoint (heels, toe tips, knees,
    wrists) lies on or above it. Candidates: the plane through any 3 keypoints that spread both
    ways (> 12 cm), and for any 2 keypoints at least 20 cm apart the plane through that line that
    is closest to the camera's level (feet side by side -> roll only). A candidate is kept when
    nothing is more than band/2 below it and it tilts at most max_tilt from the camera's up.
    Score = keypoints within `band` of it (contacts) - tilt / tilt_per_point, so a raised heel
    (high heels) does not tip the floor: it is above the toes' plane, and the plane through it
    tilts too much to win. The winner is refit through its contacts when they spread both ways."""
    cam_up = np.array([0.0, -1.0, 0.0])
    names = [n for n in FLOOR_POINTS if n in K]
    P = np.stack([K[n] for n in names])
    n = len(names)

    def judge(up, idx):
        """(up, tilt, contacts) of the plane with normal `up` through the points idx, or None"""
        up = unit(up if up @ cam_up > 0 else -up)
        tilt = math.degrees(math.acos(max(-1.0, min(1.0, up @ cam_up))))
        if tilt > max_tilt:
            return None
        h = P @ up
        floor = h[list(idx)].mean()
        if h.min() < floor - band / 2:  # something would be under the floor
            return None
        return up, tilt, np.abs(h - floor) < band

    # the level camera competes too: resting on the lowest keypoint, no tilt
    lowest = int(np.argmin(P @ cam_up))
    r = judge(cam_up, [lowest])
    best = (r[2].sum(), "camera", cam_up, r[2])
    for i in range(n):
        for j in range(i + 1, n):
            line = P[j] - P[i]
            cands = []
            if np.linalg.norm(line) > 0.20:
                l = unit(line)
                cands.append(("line", cam_up - l * (l @ cam_up), (i, j)))
            for k in range(j + 1, n):
                ext, _ = _extent(P[[i, j, k]])
                if ext[1] > 0.12:
                    cands.append(("plane", np.cross(P[j] - P[i], P[k] - P[i]), (i, j, k)))
            for kind, up, idx in cands:
                if np.linalg.norm(up) < 1e-9:
                    continue
                r = judge(up, idx)
                if r is None:
                    continue
                upn, tilt, contact = r
                score = contact.sum() - tilt / tilt_per_point
                if score > best[0]:
                    best = (score, kind, upn, contact)
    _, kind, up, contact = best
    Q = P[contact]
    if kind != "camera" and len(Q) >= 3:
        ext, vt = _extent(Q)
        if ext[1] > 0.12:
            refit = vt[2] if vt[2] @ up > 0 else -vt[2]
            if judge(refit, np.flatnonzero(contact)) is not None:
                up, kind = unit(refit), "plane"
    used = [nm for nm, c in zip(names, contact) if c]
    off = (Q - Q.mean(axis=0)) @ up
    label = {"plane": "plane", "line": "line (tilt across it only)",
             "camera": "camera level (no tilted floor fits better)"}[kind]
    info = {"kind": label, "points": used,
            "rms_off_floor_m": round(float(np.sqrt((off ** 2).mean())), 3)}
    info["roll_deg"], info["pitch_deg"] = roll_pitch(up)
    return unit(up), info


SKIN = {"hip": 0.09, "shoulder": 0.08, "heel": 0.0}  # joint -> skin (m): what really touches the floor


def contact_plane(K, names, toward):
    """(up, rms, offsets) of the plane the keypoints `names` rest on; up is on the side of `toward`.
    Hip and shoulder joints sit inside the body, so their skin is fitted, not the joint."""
    skin = np.array([SKIN.get(n.split("-", 1)[1], 0.0) for n in names])
    J = np.stack([K[n] for n in names])
    P = J
    for _ in range(4):
        c = P.mean(axis=0)
        _, sv, vt = np.linalg.svd(P - c)
        up = vt[2] if vt[2] @ toward > 0 else -vt[2]
        P = J - np.outer(skin, up)
    return up, float(sv[2] / math.sqrt(len(names))), (P - P.mean(axis=0)) @ up


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("est")
    ap.add_argument("-o", "--out", required=True)
    ap.add_argument("--base-yaw", type=float, default=0.0,
                    help="facing_yaw_deg of the base frame (adds rotate COM [0,0,+yaw])")
    ap.add_argument("--roll", type=float, default=0.0,
                    help="camera roll in degrees (dutch angle, + = camera turned clockwise)")
    ap.add_argument("--pitch", type=float, default=0.0,
                    help="camera pitch in degrees (+ = camera looking up)")
    ap.add_argument("--up", choices=["camera", "torso", "floor"], default="camera",
                    help="what is 'up': the camera's vertical (+ --roll/--pitch), the hips->neck "
                         "line, or the normal of the floor under the lowest keypoints")
    ap.add_argument("--max-tilt", type=float, default=25.0,
                    help="--up floor: largest accepted tilt from the camera's up (degrees)")
    ap.add_argument("--contacts-out", help="hand/head offsets for contacts.py "
                                           "(default: <est>_contacts.json)")
    ap.add_argument("--up-contacts",
                    help="comma list of keypoints resting on one flat surface (bed, floor), e.g. "
                         "'left-heel,right-heel,left-hip,right-hip,left-wrist,right-wrist': "
                         "'up' = the normal of the plane through them (for lying poses / a camera "
                         "looking down); overrides --up/--roll/--pitch")
    ap.add_argument("--up-torso", action="store_true",
                    help="--up-contacts: 'up' is the side the torso is on (sitting on the floor), "
                         "not the side facing the camera (lying)")
    ap.add_argument("--no-fingers", action="store_true")
    ap.add_argument("--finger-max-bend", type=float, default=110.0,
                    help="largest bend of a finger joint from the segment before it (degrees)")
    ap.add_argument("--finger-max-off", type=float, default=90.0,
                    help="drop a finger whose first segment points further than this from the hand axis")
    ap.add_argument("--no-head-roll", action="store_true")
    ap.add_argument("--plot", help="PNG with the keypoints in character space (front/side/top)")
    ap.add_argument("--hands-out", help="palm targets for hand_twist.py (default: <est>_hands.json)")
    a = ap.parse_args()

    est = json.load(open(a.est, encoding="utf-8"))
    K = {k: np.array(v, dtype=float) for k, v in est["keypoints_3d"].items()}

    def mid(p, q):
        return (K[p] + K[q]) / 2

    # ---- character frame in camera coordinates ----
    plane_info = None
    if a.up_contacts:
        names = [n.strip() for n in a.up_contacts.split(",") if n.strip()]
        torso = K["neck"] - mid("left-hip", "right-hip")
        up, rms, off = contact_plane(K, names, torso if a.up_torso else np.array([0.0, -1.0, -1.0]))
        plane_info = {"points": names, "rms_off_plane_m": round(rms, 3),
                      "off_plane_m": {n: round(float(v), 3) for n, v in zip(names, off)}}
    elif a.up == "floor":
        up, plane_info = floor_up(K, max_tilt=a.max_tilt)
    elif a.up == "camera":
        up = np.array([0.0, -1.0, 0.0])
        # undo the camera's roll (about its forward z axis) and pitch (about its x axis)
        up = rot_x(-a.pitch) @ (rot_z(a.roll) @ up)
    else:
        up = unit(K["neck"] - mid("left-hip", "right-hip"))
    up = unit(up)
    right = K["right-hip"] - K["left-hip"]
    right = unit(right - up * (right @ up))
    fwd = np.cross(up, right)  # Z x X = Y (right-handed)
    M = np.stack([right, fwd, up])  # rows: char X, Y, Z in camera coords

    def d(p, q):
        """direction p -> q in character space"""
        v = M @ unit(q - p)
        return [round(float(x), 3) for x in v]

    ops = []
    if abs(a.base_yaw) > 1e-6:
        ops.append({"op": "rotate", "bone": "COM", "deg": [0, 0, round(a.base_yaw, 2)], "space": "world"})

    hip_c = mid("left-hip", "right-hip")
    sh_c = mid("left-shoulder", "right-shoulder")
    neck = K["neck"]

    # torso: hips -> neck for the lower spine, mid-chest -> neck for the upper part
    chest = hip_c + (neck - hip_c) * 0.55
    ops.append({"op": "aim", "bone": "Spine", "dir": d(hip_c, chest)})
    ops.append({"op": "aim", "bone": "Spine1", "dir": d(hip_c, neck)})
    ops.append({"op": "aim", "bone": "Spine2", "child": "Neck", "dir": d(chest, neck)})

    # neck and head: rotation from the chest, half on each joint, from the reference pose
    turn, photo_turn = neck_head(K, not a.no_head_roll)
    ang = float(np.linalg.norm(turn))
    half = axis_angle(turn, ang / 2) if ang > 1e-6 else np.eye(3)
    tilt = rot_x(NECK_REST_PITCH)
    ops.append({"op": "set", "frames": "all", "bones": {"Neck": {"r_ref": euler_xyz(tilt.T @ half @ tilt)},
                                       "Head": {"r_ref": euler_xyz(half)}}})

    for S, s in (("L", "left"), ("R", "right")):
        ops.append({"op": "aim", "bone": f"{S} Thigh", "dir": d(K[f"{s}-hip"], K[f"{s}-knee"])})
        ops.append({"op": "aim", "bone": f"{S} Calf", "dir": d(K[f"{s}-knee"], K[f"{s}-ankle"])})
        toes = mid(f"{s}-big-toe-tip", f"{s}-small-toe-tip")
        ops.append({"op": "aim", "bone": f"{S} Foot", "dir": d(K[f"{s}-ankle"], toes)})
    fingers = {S: finger_dirs(K, s, a.finger_max_bend, a.finger_max_off)
               for S, s in (("L", "left"), ("R", "right"))}
    for S, s in (("R", "right"), ("L", "left")):
        ops.append({"op": "aim", "bone": f"{S} UpperArm", "dir": d(K[f"{s}-shoulder"], K[f"{s}-elbow"])})
        ops.append({"op": "aim", "bone": f"{S} Forearm", "dir": d(K[f"{s}-elbow"], K[f"{s}-wrist"])})
        ops.append({"op": "aim", "bone": f"{S} Hand", "child": f"{S} Finger20",
                    "dir": d(K[f"{s}-wrist"], K[f"{s}-middle-third-joint"])})
        if not a.no_fingers:
            for bone, v in fingers[S]["dirs"].items():
                ops.append({"op": "aim", "bone": f"{S} {bone}", "dir": [round(float(x), 3) for x in M @ v]})

    with open(a.out, "w", encoding="utf-8") as fo:
        fo.write('{"ops":[\n ' + ",\n ".join(json.dumps(o) for o in ops) + "\n]}\n")

    # palm targets for hand_twist.py: hand axis (wrist -> middle knuckle) and the line across the
    # knuckles (index -> little finger), both in character space
    # + each finger joint's direction in the photo's palm frame (x = across the knuckles toward
    # the little finger, y = hand axis, z = x cross y), so hand_twist.py can lay the fingers on
    # the Skyrim palm as it ends up
    hands = {}
    for S, s in (("L", "left"), ("R", "right")):
        hands[S] = {"axis": d(K[f"{s}-wrist"], K[f"{s}-middle-third-joint"]),
                    "across": d(K[f"{s}-index-third-joint"], K[f"{s}-pinky-third-joint"])}
        if not a.no_fingers:
            hands[S]["fingers_palm"] = {b: [round(float(x), 4) for x in fingers[S]["palm"] @ v]
                                        for b, v in fingers[S]["dirs"].items()}
    hands_path = a.hands_out or a.est.rsplit(".", 1)[0] + "_hands.json"
    with open(hands_path, "w", encoding="utf-8") as fo:
        json.dump(hands, fo, indent=1)

    # for contacts.py: where each wrist is relative to the eyes, the arm length that scales it to
    # the Skyrim body, and which way the elbow bends (all in character space, metres)
    eyes = mid("left-eye", "right-eye")
    contacts = {"units": "m, character space (+X right, +Y forward, +Z up)", "hands": {}, "feet": {}}
    # feet resting on the floor in the photo: close to the lowest point of the body. Joints sit
    # inside the body, so hips and shoulders count with their distance to the skin (~9 cm)
    z = {n: float(M[2] @ K[n]) for n in FLOOR_POINTS + ["left-hip", "right-hip", "left-shoulder", "right-shoulder"]}
    low = min(v - (0.09 if n.endswith(("hip", "shoulder")) else 0.0) for n, v in z.items())
    for S, s in (("L", "left"), ("R", "right")):
        h = min(z[f"{s}-heel"], z[f"{s}-big-toe-tip"], z[f"{s}-small-toe-tip"]) - low
        contacts["feet"][S] = {"above_floor_m": round(h, 3), "on_floor": h < 0.12}
    for S, s in (("L", "left"), ("R", "right")):
        sh, el, wr = K[f"{s}-shoulder"], K[f"{s}-elbow"], K[f"{s}-wrist"]
        axis = unit(wr - sh)
        bend = (el - sh) - axis * ((el - sh) @ axis)
        contacts["hands"][S] = {
            "wrist_from_eyes": [round(float(x), 4) for x in M @ (wr - eyes)],
            "arm_len": round(float(np.linalg.norm(el - sh) + np.linalg.norm(wr - el)), 4),
            "elbow_bend": [round(float(x), 3) for x in M @ unit(bend)],
            "elbow_bend_m": round(float(np.linalg.norm(bend)), 4),
        }
    contacts_path = a.contacts_out or a.est.rsplit(".", 1)[0] + "_contacts.json"
    with open(contacts_path, "w", encoding="utf-8") as fo:
        json.dump(contacts, fo, indent=1)

    # ---- summary ----
    to_cam = M @ unit(-(hip_c + np.array(est["cam_t"])))  # character -> camera
    view_yaw = math.degrees(math.atan2(to_cam[0], to_cam[1]))
    view_elev = math.degrees(math.asin(max(-1, min(1, to_cam[2]))))
    torso = M @ unit(neck - hip_c)
    knee_z = float((M @ (mid("left-knee", "right-knee") - hip_c))[2])
    summary = {
        "written": a.out, "ops": len(ops),
        "render_view_deg": round(view_yaw, 1),
        "camera_elevation_deg": round(view_elev, 1),
        "torso_lean_deg": {"back(-)/fwd(+)": round(math.degrees(math.atan2(torso[1], torso[2])), 1),
                           "side(+right)": round(math.degrees(math.atan2(torso[0], torso[2])), 1)},
        "head_from_chest_deg": {"nod(+back),tilt(+R),turn(+L)": [round(float(x)) for x in photo_turn],
                                "on_skyrim": [round(float(x)) for x in turn]},
        "knees_vs_hips_m": round(knee_z, 3),
        "hint": "seated if knees_vs_hips is near 0; standing if about -0.4",
    }
    if plane_info:
        summary["up_plane"] = plane_info
    if not a.no_fingers:
        fs = {S: {k: v for k, v in (("dropped(off_axis_deg)", f["dropped_deg"]),
                                     ("bend_limited(from_deg)", f["clamped_from_deg"])) if v}
              for S, f in fingers.items()}
        summary["fingers"] = {S: v for S, v in fs.items() if v} or "all within limits"
    print(json.dumps(summary, indent=1))

    if a.plot:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        P = {k: M @ (v - hip_c) for k, v in K.items()}
        links = [("left-hip", "right-hip"), ("left-shoulder", "right-shoulder"),
                 ("left-shoulder", "left-hip"), ("right-shoulder", "right-hip"), ("neck", "nose"),
                 ("left-ear", "right-ear")]
        for s in ("left", "right"):
            links += [(f"{s}-hip", f"{s}-knee"), (f"{s}-knee", f"{s}-ankle"),
                      (f"{s}-ankle", f"{s}-big-toe-tip"), (f"{s}-shoulder", f"{s}-elbow"),
                      (f"{s}-elbow", f"{s}-wrist"), (f"{s}-wrist", f"{s}-middle-third-joint"),
                      (f"{s}-middle-third-joint", f"{s}-middle-tip"),
                      (f"{s}-wrist", f"{s}-index-third-joint"), (f"{s}-index-third-joint", f"{s}-index-tip"),
                      (f"{s}-wrist", f"{s}-thumb-third-joint"), (f"{s}-thumb-third-joint", f"{s}-thumb-tip")]
        views = [("front (facing us)", lambda p: (-p[0], p[2])),
                 ("side (from her right)", lambda p: (p[1], p[2])),
                 ("top (forward up)", lambda p: (p[0], p[1]))]
        fig, axs = plt.subplots(1, 3, figsize=(15, 6))
        for ax, (title, pr) in zip(axs, views):
            for p, q in links:
                c = "tab:red" if "right" in p or "right" in q else "tab:blue"
                if p.startswith("left") and q.startswith("right") or p in ("neck",):
                    c = "grey"
                x0, y0 = pr(P[p]); x1, y1 = pr(P[q])
                ax.plot([x0, x1], [y0, y1], color=c, lw=2)
            ax.set_title(title); ax.set_aspect("equal"); ax.grid(alpha=.3)
        fig.suptitle("keypoints in character space (m); red = character's right")
        fig.tight_layout(); fig.savefig(a.plot, dpi=90)


if __name__ == "__main__":
    main()

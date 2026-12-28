"""Photo -> 3D body keypoints with SAM 3D Body.

Writes <out>.json with the 70 MHR keypoints (3D, camera frame: x right, y down, z forward)
and their 2D projections, plus <out>_kp2d.png (keypoints drawn on the photo).

Run with the SAM 3D Body environment's python (image2pose.py does):
usage: python estimate.py photo.jpg -o est [--bbox x0,y0,x1,y1] [--env DIR] [--body-only]
Without --bbox the person is found in two passes: whole photo, then the box around its keypoints.
--env: folder holding repo\\ (sam-3d-body code) and checkpoints\\sam-3d-body-dinov3\\
       (default: $HKX_SAM3D_DIR or ~\\work\\ai_study\\sam3d_body)
"""
import argparse
import json
import os
import sys

import cv2
import numpy as np

DEFAULT_ENV = os.environ.get("HKX_SAM3D_DIR") or os.path.expanduser(r"~\work\ai_study\sam3d_body")
ENV = sys.argv[sys.argv.index("--env") + 1] if "--env" in sys.argv else DEFAULT_ENV
sys.path.insert(0, os.path.join(ENV, "repo"))
os.environ.setdefault("MOMENTUM_ENABLED", "")  # do not look for the optional `mhr` package

from sam_3d_body import SAM3DBodyEstimator, load_sam_3d_body  # noqa: E402
from sam_3d_body.metadata.mhr70 import mhr_names  # noqa: E402

LINKS = [
    ("left-hip", "right-hip"), ("left-shoulder", "right-shoulder"),
    ("left-shoulder", "left-hip"), ("right-shoulder", "right-hip"),
    ("left-hip", "left-knee"), ("left-knee", "left-ankle"), ("left-ankle", "left-big-toe-tip"),
    ("right-hip", "right-knee"), ("right-knee", "right-ankle"), ("right-ankle", "right-big-toe-tip"),
    ("left-shoulder", "left-elbow"), ("left-elbow", "left-wrist"),
    ("right-shoulder", "right-elbow"), ("right-elbow", "right-wrist"),
    ("neck", "nose"), ("left-ear", "right-ear"),
]
for side in ("left", "right"):
    for f in ("thumb", "index", "middle", "ring", "pinky"):
        chain = [f"{side}-wrist", f"{side}-{f}-third-joint", f"{side}-{f}-second-joint",
                 f"{side}-{f}-first-joint", f"{side}-{f}-tip"]
        LINKS += list(zip(chain[:-1], chain[1:]))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("image")
    ap.add_argument("-o", "--out", required=True, help="output prefix")
    ap.add_argument("--env", default=DEFAULT_ENV)
    ap.add_argument("--ckpt", help="checkpoint folder (default: <env>\\checkpoints\\sam-3d-body-dinov3)")
    ap.add_argument("--bbox", help="x0,y0,x1,y1 of the person (default: whole image)")
    ap.add_argument("--body-only", action="store_true", help="skip the hand decoder")
    a = ap.parse_args()
    a.ckpt = a.ckpt or os.path.join(a.env, "checkpoints", "sam-3d-body-dinov3")

    model, cfg = load_sam_3d_body(
        checkpoint_path=os.path.join(a.ckpt, "model.ckpt"),
        mhr_path=os.path.join(a.ckpt, "assets", "mhr_model.pt"),
        device="cuda",
    )
    est = SAM3DBodyEstimator(sam_3d_body_model=model, model_cfg=cfg)

    # cv2.imread cannot open non-ASCII paths on Windows; imdecode also applies the EXIF rotation
    try:
        img = cv2.imdecode(np.fromfile(a.image, dtype=np.uint8), cv2.IMREAD_COLOR)
    except (OSError, cv2.error):
        img = None
    if img is None:
        sys.exit(f"cannot read {a.image}")
    h, w = img.shape[:2]
    rgb = cv2.cvtColor(img, cv2.COLOR_BGR2RGB)
    if a.bbox:
        box = [float(v) for v in a.bbox.split(",")]
        box = [max(0, box[0]), max(0, box[1]), min(w, box[2]), min(h, box[3])]
        if len(box) != 4 or box[2] - box[0] < 8 or box[3] - box[1] < 8:
            sys.exit(f"bad --bbox {a.bbox} for a {w}x{h} photo")
    else:
        # the whole photo misplaces hidden limbs; a box around the person does not
        first = est.process_one_image(rgb, bboxes=None, inference_type="body")
        if not first:
            sys.exit("no person found")
        p = np.asarray(first[0]["pred_keypoints_2d"], dtype=float)
        lo, hi = p.min(axis=0), p.max(axis=0)
        m = 0.08 * max(hi - lo)
        box = [max(0, lo[0] - m), max(0, lo[1] - m), min(w, hi[0] + m), min(h, hi[1] + m)]
        if box[2] - box[0] < 8 or box[3] - box[1] < 8:
            box = [0, 0, w, h]
    outs = est.process_one_image(rgb, bboxes=np.array(box, dtype=np.float32).reshape(1, 4),
                                 inference_type="body" if a.body_only else "full")
    if not outs:
        sys.exit("no person found")
    o = outs[0]

    kp3 = np.asarray(o["pred_keypoints_3d"], dtype=float)
    kp2 = np.asarray(o["pred_keypoints_2d"], dtype=float)
    res = {
        "image": os.path.abspath(a.image), "width": w, "height": h,
        "focal_length": float(np.asarray(o["focal_length"]).reshape(-1)[0]),
        "cam_t": np.asarray(o["pred_cam_t"], dtype=float).tolist(),
        "bbox": np.asarray(o["bbox"], dtype=float).tolist(),
        "frame": "camera: x right, y down, z forward (metres)",
        "keypoints_3d": {n: kp3[i].round(5).tolist() for i, n in enumerate(mhr_names)},
        "keypoints_2d": {n: kp2[i].round(1).tolist() for i, n in enumerate(mhr_names)},
    }
    with open(a.out + ".json", "w", encoding="utf-8") as f:
        json.dump(res, f, indent=1)

    # 2D check picture
    vis = img.copy()
    idx = {n: i for i, n in enumerate(mhr_names)}
    lw = max(2, int(round(max(h, w) / 500)))
    for p, q in LINKS:
        c = (60, 60, 255) if p.startswith("right") or q.startswith("right") else (255, 140, 40)
        if p.startswith("left") and q.startswith("right"):
            c = (200, 200, 200)
        a2, b2 = kp2[idx[p]], kp2[idx[q]]
        cv2.line(vis, (int(a2[0]), int(a2[1])), (int(b2[0]), int(b2[1])), c, lw, cv2.LINE_AA)
    for x, y in kp2:
        cv2.circle(vis, (int(x), int(y)), lw + 1, (0, 255, 255), -1, cv2.LINE_AA)
    cv2.imencode(".png", vis)[1].tofile(a.out + "_kp2d.png")

    print(json.dumps({"written": [a.out + ".json", a.out + "_kp2d.png"], "bbox": res["bbox"]}))


if __name__ == "__main__":
    main()

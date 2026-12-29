# hkxposer-cli

Command-line companion of hkxPoser: read a Skyrim SE `.hkx` animation as numbers (JSON) and edit it
with a list of operations. Made so that scripts and Claude Code can inspect and change animations
without the GUI.

- Lives next to `hkxPoser.exe` (installed: `D:\util\hkxPoser-sse-002\hkxposer-cli.exe`) and uses the
  same `bin\` Havok tools and `resources\skeleton.bin`.
- Input: `.hkx` (any Havok packfile; converted with hct + hkdump-bin) or an hkdump `.bin`.
- Output of read commands: JSON on stdout (or `-o file.json`). Errors: one line on stderr, exit code 1.
- `apply` writes `.hkx` (hkconv, spline compressed) or `.bin` (lossless, for intermediate steps).
- Open the result in the editor: `hkxPoser.exe out.hkx`; after another `apply` on the open file press
  **F5** (File > Reload from Disk).

## Conventions

| Item | Meaning |
|---|---|
| Units | game units, about 70 per metre (1 unit ≈ 1.43 cm) |
| `p` | joint position in character space: **Z up, +Y forward, +X = the character's right** |
| `r` | local rotation, Euler degrees `[x, y, z]`, applied X then Y then Z in the parent's axes (same numbers as the Transform window) |
| `t` | local translation from the parent joint |
| `from_ref` / `ref_deg` | rotation away from the skeleton's reference (bind) pose, in the bone's own axes (Euler / total angle). 0 = bind pose |
| `dir` | unit vector from the joint toward its child = which way the limb points |
| `summary.facing` | where the hips face (perpendicular to the thigh line), `facing_yaw_deg` 0 = +Y, 90 = +X |
| frames | 0-based, inclusive: `12`, `10-40`, `10-end`, `all` |
| bone names | full `NPC L UpperArm [LUar]`, code `LUar`, short `L UpperArm`, index `#28`, or a part that matches one bone |
| `--set` | `body` (default: 24 main bones), `all`, or a list `"Head,LUar,R Hand"` |

Main body bones (`--set body`): Root, COM, Pelvis, Spine, Spine1, Spine2, Neck, Head,
L/R Clavicle, UpperArm, Forearm, Hand, Thigh, Calf, Foot, Toe0.

## Read commands

```powershell
hkxposer-cli info  anim.hkx                       # frames, duration, fps, tracks, annotations, loop_gap
hkxposer-cli bones --set body                      # skeleton bones (index, name, short, code, parent)
hkxposer-cli pose  anim.hkx --frame 30             # one frame: summary + body bones
hkxposer-cli pose  anim.hkx --frame 30 --set "Head,L Hand" --quat
hkxposer-cli track anim.hkx --bone Head --frames 0-60 --step 5    # one bone over time
hkxposer-cli diff  anim.hkx --frame 0 --frame2 40  # what moves between two frames, biggest first
hkxposer-cli diff  a.hkx b.hkx --frame 10          # same frame of two files
hkxposer-cli export anim.hkx --step 10 -o anim.json               # many frames (large)
```

`pose` output (shortened):

```json
{
  "frame": 0, "time_s": 0, "frames": 274,
  "summary": {
    "lowest_foot_z": 2.87, "facing": [0.17, 0.98, 0], "facing_yaw_deg": 9.9,
    "joints": {"Pelvis": [-2.31, 0.42, 38.97], "Head": [-1.99, 9.57, 87.87], "L Hand": [-10.12, 23.21, 43.2]}
  },
  "bones": {
    "NPC Head [Head]": {"r": [14.34, -1.8, -3.14], "t": [0, 0, 7.393], "from_ref": [3.4, -2.4, -2.7],
                        "ref_deg": 4.9, "p": [-1.99, 9.57, 87.87], "dir": [-0.072, 0.946, 0.317]}
  }
}
```

Reading tips: a sitting pose has the pelvis around z ≈ 35-45 and the feet forward (+Y); standing
pelvis ≈ 65-70, head ≈ 120. `diff` is the quickest way to see what an animation does.

## Pictures: render

```powershell
hkxposer-cli render anim.hkx -o pose.png --frame 30                       # skeleton: front, side, top
hkxposer-cli render anim.hkx -o walk.png --frames 0-38 --step 13 --views front,side
hkxposer-cli render edited.bin -o check.png --frames 20,50 --ghost original.hkx   # before (grey) / after
hkxposer-cli render anim.hkx -o body.png --mesh --frames 0,30 --views front,side,back,45
```

- Default: **skeleton diagram**, orthographic, drawn without the GPU. Rows = frames, columns = views
  (`front` looking at the face, `side` from the character's right so forward points right,
  `back`, `top` with forward up). Blue = left, red = right, grey = centre, the head circle has a line
  toward the eyes. Floor (z = 0) as a brown line, grid every 10 units, height labels every 35.
  One scale for the whole sheet, so sizes compare between frames and views.
- `--ghost <file>` draws another animation (same frame, or `--ghost-frame N`) in light grey behind:
  the quickest check of an edit. `--labels` names the main joints. `--yaw DEG` turns the character
  before drawing. `--cell PX` = size of one picture (default 420). `--set` as for `pose`
  (default: body + fingers).
- `--mesh`: the body as in the editor (textured, perspective), rendered off screen by
  `hkxPoser.exe --render` (needs the GPU and the editor's data folder). `--views` takes
  `front`, `side`, `back` or an angle (0 = front, 90 = from the right).
  Works on `.bin` work files too (the editor reads hkdump `.bin` directly).
- `--scene <file.scene.xml>` draws reference objects (walls, stools, counters, furniture) with
  the character: shaded see-through shapes in the skeleton diagram (faces seen edge-on as lines),
  solid colours in `--mesh`. Props within 35 units of the body join the framing (never higher
  than the body). `--floor` adds the floor grid to `--mesh` (on also when the scene says `floor="true"`).
- The PNG path is printed as JSON (`written`). Open it to look at the pose.

## Scenes: props around the character

A scene is a small XML file, normally `<animation>.scene.xml` next to the animation (the editor
loads it with the animation; View > Props & Scene edits and saves it). It is never written into
the `.hkx`.

```xml
<scene floor="true">
  <prop name="Wall"  kind="box" size="210 10 196" position="0 -45 0" color="#999A9E" opacity="0.45" />
  <prop name="Stool" kind="nif" path="furniture\woodenbarstool01.nif" marker="0" opacity="0.7" />
  <prop name="Bar"   kind="nif" path="clutter\barset\barstraight01.nif" position="0 45 0" />
  <prop name="Seat"  kind="cylinder" size="25 25 52" position="0 -8 0" />
</scene>
```

- Character space: Z up, +Y = where the character faces, origin = the character's root on the floor,
  70 units ≈ 1 m.
- `kind="box"`: `size` = width (X) depth (Y) height (Z), origin at the bottom centre.
  `kind="cylinder"`: `size` = diameter, unused, height. `kind="nif"`: a Skyrim SE / VR mesh;
  `path` is relative to `<exe>\data\props\` (or absolute). Static geometry only (skinned and hidden
  shapes, editor markers and collision are skipped). Skyrim LE meshes must be converted first.
- `marker="N"`: furniture marker N of the nif (from `props info`). The prop is placed so that the
  character's root stands on the marker, facing its heading. Only X/Y of the marker are used: sit and
  sleep animations already lift the pelvis to the seat / mattress (checked: vanilla `aobarstoolidle`
  on `woodenbarstool01`, chair sits on `commonchair01`), so the root stays on the floor.
- `position`, `rotation` (degrees, X then Y then Z, fixed axes), `scale` (nif), `color` `#RRGGBB`,
  `opacity` 0.05-1, `visible`: applied after the marker alignment, in character space.
- Built-in shapes (`props presets`, and the editor's Add Shape): Wall, Stool, Bar Counter,
  Chair Seat, Bed, Table, Box, Step.

```powershell
hkxposer-cli props list --filter furniture,stool        # vanilla meshes in the game's Meshes*.bsa
hkxposer-cli props extract meshes\furniture\woodenbarstool01.nif clutter\barset\barstraight01.nif
hkxposer-cli props info furniture\woodenbarstool01.nif   # size, shapes, markers (sit / sleep / lean)
hkxposer-cli render pose.hkx -o check.png --mesh --scene pose.scene.xml --views front,side,45
```

- `props` finds the game's Data folder from the registry (Skyrim VR first, then SE) or `--data <folder>`.
  Archives: v104 (LE, zlib) and v105 (SE / VR, LZ4). Extracted files go to `<exe>\data\props\`.
- Useful vanilla meshes: stools `furniture\woodenbarstool01.nif` (seat 47); bar counter
  `clutter\barset\barstraight01.nif` (64 wide, 78 high, overhang toward -Y: put it at +Y in front of
  a stool, no rotation) and `barcornerin01 / out01 / left01 / right01`; counters `clutter\counterset\*`;
  chairs `furniture\common\commonchair01.nif` (seat 34), `furniture\noble\noblechair01.nif`;
  benches `furniture\common\commonbench01.nif` (3 markers); beds `furniture\common\commonbed01.nif`,
  `furniture\noble\noblebedsingle01.nif` (mattress 37); lean markers `furniture\counterleanmarker.nif`,
  `furniture\wallleanmarker.nif` (markers only, no geometry: add a Wall / Bar Counter shape).

## Edit: apply

```powershell
hkxposer-cli apply in.hkx edits.json -o out.hkx [--force]
```

`edits.json` is `{"ops": [ ... ]}` (or just the array). Operations run in order on the result of
the previous one. Unknown keys are errors (no silent typos). The input file is never changed;
`-o` must not exist unless `--force`.

| op | keys | does |
|---|---|---|
| `rotate` | `bone`, `deg` [x,y,z], `space` local\|parent\|world (default local), `frames` (default all), `blend_in`, `blend_out` | adds a rotation on top of the existing motion |
| `aim` | `bone`, `dir` [x,y,z] (character space), `space` (`palm`: `dir` of a finger bone in palm coordinates of its hand as it is now: x = across the knuckles from index to little finger, y = hand axis, z = x × y), `child` (default: the bone's limb child), `frames`, `blend_in`, `blend_out` | turns the bone so the line joint → child points along `dir` (shortest turn, in world space). Use `child` for bones without one limb child, e.g. `"child": "R Finger20"` for a hand, `"child": "NPCEyeBone"` for the head (gaze) |
| `move` | `bone`, `by` [x,y,z], `space` parent\|world\|local (default parent), `frames`, `blend_in`, `blend_out` | adds a translation |
| `set` | `frames`/`frame` (required), `bones`: { name: { `r` \| `r_ref` \| `q`, `t` } } | sets absolute local values (`r_ref` = relative to the bind pose, like `from_ref`) |
| `copy_pose` | `from` (frame), `to` (frames), `bones` (default all), `file` (default this animation) | copies a pose onto frames |
| `additive` | `file` (required), `ref` (frame of `file` taken as neutral, default 0), `weight` (default 1), `bones` (default all), `exclude`, `match_length` (default true) | adds the motion of another animation (relative to its `ref` frame, in each bone's own axes) on top of this one: a static pose gets the idle's breathing/sway. With `match_length` the animation first takes the other one's frame count and duration (holding its pose); the other animation loops if this one is longer |
| `crossfade` | `file` (required), `frames` (part of `file`, default all), `blend` (frames, default 10), `at` (frame of this animation where the blend starts, default last − blend), `ease` (default true) | joins another animation after this one: frames `at..at+blend` blend into the first `blend+1` frames of `file` (weight 0 → 1), this animation's frames after that are dropped and the rest of `file` follows. `blend: 0` is a hard cut at `at`. Events before the middle of the blend come from this animation, later ones from `file`. A different frame rate is resampled; tracks `file` lacks keep this animation's pose. Animations with root motion are refused |
| `mirror` | `frames` (default all), `annotations` / `root_motion` (default true when all frames are mirrored) | swaps left and right (mirror across the character's YZ plane, X → -X): each bone takes its partner's motion, reflected. Partners are found by name (`L`/`R`, `[L`/`[R`, `SkirtL`/`SkirtR`, `LeftWing`/`RightWing`, `LB`/`RB`, `LT`/`RT`, `Shield`/`Weapon`). `annotations` swaps Left/Right in event texts (`FootLeft` → `FootRight`); `root_motion` mirrors extracted motion. Mirroring twice gives the original back |
| `loop` | `blend` (frames, default a quarter of the animation), `split` (default false), `bones` (default all), `exclude` | makes the last frame equal the first so the animation loops without a jump. The gap is faded in as an offset over the last `blend` frames (the motion underneath is kept). With `split` the gap is shared: the end goes half way and frames `0..blend-1` the other half, so frame 0 changes too. The result shows `gap_before` / `gap_after` |
| `ik` | `bone` (`R Hand`, `L Foot` ...), `target` ([x,y,z] in character space, or `{"bone": "NPCEyeBone", "offset": [x,y,z]}` = that joint plus an offset in character axes, frame by frame), `pole` (direction the elbow / knee points to; default: as it bends now), `weight` 0..1 (default 1), `keep_rotation` (default true: the hand / foot keeps its character-space rotation), `frames`, `blend_in`, `blend_out` | two-bone IK: turns upper arm + forearm (thigh + calf) so that the hand / foot joint gets to `target`. Out of reach, the limb is stretched toward it. Result: `reached`, `error` (largest distance left), `max_moved` |
| `seat` | `ref` (required, a sitting animation), `thighs` (default true), `thigh_tol` (default 5), `frames` | sits the character like `ref`: the whole body moves up or down by one amount until its lowest pelvis is at that of `ref`. When `ref` sits on a chair (`ref_kind`), a thigh hanging more than `thigh_tol` degrees lower than the lowest one of `ref` is lifted to it (same angle in every frame) and the ankle keeps its height |
| `floor` | `z` (floor, default 0), `hand` (lowest wrist above it, default 2), `ankle` (lowest ankle above it: a number, `ref`, or `sole` = as high as the sole of the foot needs; default `ref` when `ref` is given, else `sole`), `ref` (a sitting animation), `raise_body` (default false), `frames` | feet and hands under the floor are brought up to it: a foot by the calf (the knee stays), a hand by the whole arm (its x / y stay). On a ledge (`kind`) feet and the hands in front of the knees hang free and are left alone. Standing legs are only reported (`note`); `raise_body` moves the whole body up instead of bending the legs, by the same amount in all frames. Run `finger_floor` after it for the fingers |
| `finger_limit` | `max_bend` (default 110), `max_off` (default 90, 180 = off), `reset` (`bind`, or an animation file) + `reset_frame`, `hands` (`L`, `R`, `both`), `frames` | a finger joint bent more than `max_bend` degrees from the segment before it is turned back to that. A finger whose first bone points more than `max_off` degrees off the hand axis counts as broken and gets the reset rotation in all of `frames`. Result per hand: `limited_from_deg` (largest bend found), `reset`. Use `max_off: 180` for tight fists |
| `finger_floor` | `z` (floor, default 0), `clearance` (finger thickness, default 0.8), `hands`, `frames` | hands going through the floor are laid flat on it: the hand turns at the wrist until its knuckles are above the floor, then the fingers are raised. The wrist does not move; frames where it is under the floor are left alone (`note`) |
| `tween` | `from`, `to`, `bones` (default all), `ease` (default true) | rebuilds the frames between from and to by interpolation (ease in/out or linear) |
| `delete` | `frames` | removes frames, keeps the frame rate |
| `insert` | `after` (-1 = start), `frames`, `file` (default this animation) | inserts a copy of frames after a frame |
| `duration` | `seconds` or `fps` | sets the length (playback speed); frames stay |
| `speed` | one of `factor` (2 = twice as fast, 0.5 = half speed), `seconds` (new length of the range), `to_frames` (new frame count of the range); `frames` (default all) | resamples the range at the same frame rate (slerp between neighbouring frames), so it plays faster or slower and the frame count changes. Frames after the range move; the range's first and last frames are kept exactly. Annotation times and root motion follow. Use it to speed up or slow down one part; `duration` changes the whole animation without new frames |

Spaces for `rotate` / `move`:
- `local`: the bone's own axes (left-drag in the Transform window).
- `parent`: the parent bone's axes, rotating about the joint itself.
- `world`: character space (Z up, +Y forward), rotating about the joint itself.

`blend_in: N` fades the edit in over N frames from the start of the range (weight 0 at the first
frame), `blend_out: N` fades it out before the end, with ease in/out. Without blends the edit is
applied fully on every frame of the range.

Example: turn the head 20° to the left (+Z = counter-clockwise seen from above) over 10 frames and hold, lower the body 5 units,
give the right hand a pose from another file:

```json
{ "ops": [
  { "op": "rotate", "bone": "Head", "deg": [0, 0, 20], "space": "world", "frames": "0-end", "blend_in": 10 },
  { "op": "move", "bone": "COM", "by": [0, 0, -5], "space": "world" },
  { "op": "copy_pose", "file": "wave.hkx", "from": 12, "to": "40-60", "bones": ["R Hand", "R Forearm"] },
  { "op": "tween", "from": 30, "to": 40, "bones": ["R Hand", "R Forearm"] }
] }
```

Relative paths in `file`, `ref` and `reset` are relative to the edits JSON.

Posing from a picture: `aim` is usually easier than `rotate`, because the target is a direction you
can read off the picture. Example (seated, leaning back, right forearm along an armrest, hand hanging
over its end, gaze forward, head tilted toward the right shoulder):

```json
{ "ops": [
  { "op": "aim", "bone": "Spine1", "dir": [0, -0.3, 1] },
  { "op": "aim", "bone": "R Forearm", "dir": [0.05, 1, -0.05] },
  { "op": "aim", "bone": "R Hand", "child": "R Finger20", "dir": [0.05, 0.4, -1] },
  { "op": "aim", "bone": "Head", "child": "NPCEyeBone", "dir": [0, 0.93, 0.3] },
  { "op": "rotate", "bone": "Head", "deg": [0, 14, 0], "space": "world" }
] }
```

Aim parents before children (spine → neck → head, upper arm → forearm → hand): aiming a parent
moves everything below it.

Bringing a static pose to life: build the pose from frame 0 of an idle, then layer the idle back on
top. Bones you posed far from the idle (here a raised arm) can be left out so they stay still:

```json
{ "ops": [
  { "op": "additive", "file": "D:\\util\\hkxPoser-sse-002\\win32\\idlesitledge.hkx", "ref": 0,
    "exclude": "L UpperArm,L Forearm,L Hand,L Finger10,L Finger20" }
] }
```

Use the frame the pose was built from as `ref`; then a bone you did not change plays exactly as in
the idle. A contact (hand on a ledge) can slide a little when its arm was re-aimed.

The editor has the same operation as Layer > Add Additive Layer (Ctrl+Shift+A): pick the idle,
reference frame, weight and bone groups, watch the live preview, Apply (one undo step). Both call
`AnimOps.Additive`, so the same settings give the same file.

Making an edited idle loop: Skyrim plays the last frame at the end of the duration and continues
from frame 0, so a looping animation needs last frame = first frame (vanilla idles are made that
way). `info` shows the jump as `loop_gap` (`deg` = largest rotation difference, `move` = largest
local translation difference, and the bones they are on). An edit that changes only the end (a
`rotate` with `blend_in` running to the last frame, an `insert` at the end) opens the gap; `loop`
closes it:

```json
{ "ops": [
  { "op": "rotate", "bone": "Head", "deg": [0, 0, 25], "space": "world", "frames": "60-end", "blend_in": 20 },
  { "op": "loop", "blend": 20 }
] }
```

Here the head turns back over the last 20 frames. A bigger `blend` gives a slower, smoother
return; `split` halves how far each end moves when the gap is large. `loop` matches poses, not
speed: if the motion runs in a different direction at the two ends, it still turns at the seam.

Chaining animations: sit down, idle, stand up as one clip, with 8-frame blends:

```json
{ "ops": [
  { "op": "crossfade", "file": "idlesitledge.hkx", "blend": 8 },
  { "op": "crossfade", "file": "standup.hkx", "blend": 8 }
] }
```

The animations are not moved: each one plays where its own root and COM are, so they should share a
start position (vanilla clips of one furniture set do). Check the joins with `render --frames` around
`blend_frames`.

## Pose from a photo: image-pose

```powershell
hkxposer-cli image-pose photo.jpg -o pose.hkx
hkxposer-cli image-pose photo.jpg -o pose.hkx --bbox 190,270,1820,1334 --pose floor --work work\
```

Reads the body pose of one person from a photo, drawing or screenshot and writes a static animation
(30 frames, 1 s; `--length` to change). In the editor: **Pose > Pose from Image** (Ctrl+I), or drop an
image on the window. About 20 s per photo on an RTX 4070 Ti SUPER; an NVIDIA GPU is required.

| Option | Meaning |
|---|---|
| `--bbox x0,y0,x1,y1` | box around the person in photo pixels. Default: found from a first pass over the whole photo; give it when there are several people |
| `--pose` | `auto` (default), `standing`, `kneeling`, `chair`, `ledge` (legs hanging), `floor`, `lying`, `prone`. Picks the base animation, what counts as "up" and the contact rules. `auto` is a guess from how the body is bent (`pose_guess`, `decided_on` in the output); a photo does not show gravity, so check it. `ledge` and `prone` on a bent body are only used when asked for |
| `--base`, `--base-frame` | another base animation instead of the sample in `win32\` |
| `--roll`, `--pitch` | camera tilt in degrees (roll + = vertical lines lean right at the top). Default: estimated |
| `--no-fingers` | leave the fingers as in the base |
| `--work` | keep the working files: `pose.json` (edit list for `apply` on `base.bin`), `est.json`, `est_kp2d.png` (joints drawn on the photo: look at it first when a limb is wrong) |
| `--keypoints est.json` | use the joints of an earlier run (3 s instead of 20), e.g. to try another `--pose` |
| `--env` | SAM 3D Body folder |

Steps (`photo\*.py` next to the exe): SAM 3D Body gives 3D joints; they become `aim` edits on the base;
the neck and head take the head's rotation from the chest (half each, from the reference pose, limited to
what a neck can do); seat height, feet and hands on the floor and hands near the head are corrected; palms and fingers follow, and a hand going
through the floor is laid flat on it (`finger_floor`, not for `ledge`).
Only the skeleton is reproduced. Limbs hidden or outside the picture are guesses.

Setup (not included): a folder with `.venv\` (Python 3.12, torch with CUDA, the packages SAM 3D Body needs),
`repo\` (github.com/facebookresearch/sam-3d-body) and `checkpoints\sam-3d-body-dinov3\` (gated on Hugging Face).
Searched in `HKX_SAM3D_DIR`, `data\sam3d_dir.txt` (written by the editor when you choose the folder), then
`%USERPROFILE%\work\ai_study\sam3d_body`. The base samples are vanilla animations in `win32\`: `mt_idle`,
`animobjectchairdrinkingidlebase`, `idlesitledge`, `idlesit_crosslegged`, `idlelaydown`, `bedroll_frontsleep`.

## Workflow for an agent

1. `info` → frame count and length. `diff --frame 0 --frame2 <last>` / `track` → what moves.
2. `pose --frame N` for the frames that matter. Check `summary` (height, facing, hands, feet), and
   `render` those frames to see the pose.
3. Write `edits.json`; `apply ... -o work.bin` (lossless) and check with `pose` / `diff` against the
   original and `render work.bin --ghost original.hkx` (look at the picture). Repeat.
4. Convert the result: `apply work.bin none.json -o final.hkx` with `none.json` = `{"ops": []}` (or apply
   the edits straight to `.hkx`), then open it in hkxPoser to look at it (`hkxPoser.exe final.hkx`, F5 to reload).

## Limits

- `.hkx` output goes through hkconv spline compression: up to ~3° / 0.5 unit difference when read back.
- Tracks are matched to skeleton bones by index (as in the editor). The bundled skeleton has 126 bones;
  animations with another track count (e.g. 242 for XPMSE) get a `note` in `info` / `pose`, and
  bones far down the list may be mismatched.
- `delete` / `insert` do not move annotations (event times) or root motion yet (same as the editor).
- Float tracks are kept as they are.
- `mirror` uses the bundled skeleton's bind pose to line up left and right bone axes; tracks past the
  skeleton (XPMSE extras: breasts, tail, weapons) are not mirrored. Root motion mirroring flips x and the
  turn angle and has not been checked against a game animation yet.

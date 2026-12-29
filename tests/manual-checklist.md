# Manual check (GUI)

Run after a change that touches Viewer/Form code. `tests/run-roundtrip.ps1` covers file read/write only.
Menu names below are the stage-1 layout (File/Edit/Pose/Clip/Layer/Bone/View/Help). F1 lists every key.

## Files and clipboard

| # | Action | Expected |
|---|---|---|
| 1 | Start hkxPoser from a shortcut whose "Start in" is another folder, drop an .hkx | Loads (hct finds win32.hko) |
| 2 | Open a bed sleep animation (float tracks, e.g. bed_leftsleep) | Loads; previously failed silently |
| 3 | Pose > Paste (Ctrl+V / Ctrl+Shift+V) / Clip > Insert Clip before anything was copied | Message "No ... has been exported yet", no crash |
| 4 | Pose > Copy Pose (Ctrl+E) on frame A, go to frame B, Ctrl+Shift+V | Pose of A applied as offset at B; Ctrl+Z undoes it |
| 5 | Mark In (Ctrl+F) at S, go to E, Ctrl+V | Frame E = copied pose, S..E eased (Bezier) |
| 6 | Move to the last frame (End or timeline) | Shows the last frame (not frame 0) |
| 7 | Mark In, go to E, Clip > Delete Range, Yes, Save, reopen | Asks first; frame count reduced; game playback speed unchanged |
| 8 | Clip > Copy Range (S..E), go to another frame, Clip > Insert Clip | Clip inserted after the current frame |
| 9 | Insert a clip copied from a different skeleton (e.g. 97 vs 242 tracks) | Refused with a message |
| 10 | File > Save As, load the saved file in game | Plays as expected |

## Controls (stage 1)

| # | Action | Expected |
|---|---|---|
| 11 | Start the app, press → without clicking anything | Frame advances (no text box has focus at start) |
| 12 | ← / → / Shift+← / Shift+→ / Home / End | -1 / +1 / -10 / +10 / first / last frame |
| 13 | P | Plays at the file's speed; P again stops; status shows ▶ / ■ |
| 14 | Ctrl+F at frame 10, go to 40 | Timeline shows green flag at 10, blue range 10..40; status "In 10 → 40 (31 frames)"; I jumps back to 10 |
| 15 | Go before Mark In | Range turns red |
| 16 | Space, then Q/W A/S Z/X | COM rotates by the step shown in the status bar; Shift = 1/5 of it |
| 17 | [ and ] | Step goes through 0.5/1/3/5/10/15/45°; Transform "Key step" follows |
| 18 | Undo / Redo after mouse drag and after key rotation | One undo step per drag / per key press-and-release |
| 19 | Transform window: drag Loc X/Y/Z and Rot X/Y/Z with left and right button | Bone moves; values in the boxes follow |
| 20 | Type 10 in Rot X, Enter | Bone gets exactly 10.0°, other values unchanged; shortcuts work again right after; Ctrl+Z restores |
| 21 | Type "abc", Enter | Box flashes red, nothing applied; Esc restores the shown value |
| 22 | F1 | Shortcut list grouped by menu; Esc closes |
| 23 | Help > Edit keymap.xml, change a key, save, Help > Reload Keymap | Menu and F1 show the new key; a duplicate key gives a warning |
| 24 | Delete keymap.xml, start the app | File is recreated with defaults |
| 25 | `hkxPoser.exe some.hkx` | Starts with that file open |
| 26 | With a file open, change it with `hkxposer-cli apply ... -o <same file> --force`, press F5, OK | Reloads, stays on the same frame, status "Reloaded ..." |
| 27 | Clip > Inbetween, Delete Range, Insert Clip, Bake (now via Core\AnimOps) | Same results as before |
| 28 | View > Floor Grid (Ctrl+L) on / off | Grid at z = 0, red line = X, green arrow = facing (+Y); status shows the selected bone's z |
| 29 | Lower the COM until a foot goes under the floor | Orange rings on joints below z = 0, status "⚠ … under the floor" |
| 30 | View > Props & Scene (Ctrl+P): Add Shape Wall, Stool, Bar Counter; change position / size / colour / opacity | Shapes appear see-through, follow the values at once |
| 31 | Add Game Mesh, search "stool", add woodenbarstool01 | Copied to data\props, placed on its sit marker (Marker 0) |
| 32 | Save Scene, close, open the animation again | `<name>.scene.xml` next to the animation; props come back with the animation |
| 33 | Ctrl+Shift+P | All props hidden / shown |
| 34 | Open a static pose, Layer > Add Additive Layer (Ctrl+Shift+A), Browse an idle (win32\idlesitledge.hkx) | Timeline takes the idle's length, playback starts, the pose breathes |
| 35 | In the dialog: weight 0 / 0.5 / 2, Torso & Head, untick L Arm, change Reference frame | Preview follows each change at once; the bone count in the status line changes |
| 36 | Apply, then Ctrl+Z, Ctrl+Y | Undo brings back the static pose and its frame count, Redo the layered one |
| 37 | Open the dialog again, Cancel | Animation unchanged; idle, weight and bone choice remembered from last time |
| 38 | Pose > Pose from Image (Ctrl+I), open a photo, Make Pose | After ~20 s joints are drawn on the photo and the editor shows the pose behind the dialog |
| 39 | Choose another Body position, Make Pose | ~3 s, the pose changes |
| 40 | Only frame N, Apply, then Ctrl+Z, Ctrl+Y | Only that frame changes; undo restores animation and bone offsets, redo brings the pose back |
| 41 | Drag a box around one of several people; click the photo | That person is used; the click removes the box |
| 42 | Stop, or close the dialog while it runs | Ends within a second or two, animation unchanged, no python.exe left |
| 43 | Drop a .jpg / .png on the main window | The dialog opens with it |
| 44 | Pose > Fix Fingers on an animation with a hand through the floor | The hand lies on the floor in the preview; the status names what was changed per hand |
| 45 | Change bend, floor height, hands, Only frame N; Apply, Ctrl+Z, Ctrl+Y | Preview follows; one undo step, bone offsets come back with undo |
| 46 | Cancel | Animation and offsets as before |
| 47 | Ctrl + left-drag a hand, then a foot | The joint follows the mouse, arm / leg bends naturally, hand / foot keeps its direction, camera does not turn; status bar says "Out of reach" when it is; Ctrl+Z takes back the whole drag |
| 48 | Ctrl + left-drag an elbow / a knee | It swings around, the hand / foot stays |
| 49 | Ctrl + left-drag an empty spot; plain left-drag on a hand | Camera turns as before; the bone is selected as before |
| 50 | Ctrl-drag a hand while playing | Playback stops, the shown frame is edited |
| 51 | Pose > Fix Contacts on a pose sitting too low; Browse to a chair idle | Body at the seat height, thighs lifted, feet on the floor in the preview; status names what was changed |
| 52 | Change floor height, wrist height, ankles, raise the body, Only frame N; Apply, Ctrl+Z, Ctrl+Y; then Cancel | Preview follows; one undo step; Cancel leaves everything as before |

Clipboard files: `<exe folder>\tmp\pose_temp.dat`, `<exe folder>\tmp\anime_temp.dat`. Keymap: `<exe folder>\keymap.xml`.

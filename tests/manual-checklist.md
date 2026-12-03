# Manual check (GUI)

Run after a change that touches Viewer/Form code. `tests/run-roundtrip.ps1` covers file read/write only.

| # | Action | Expected |
|---|---|---|
| 1 | Start hkxPoser from a shortcut whose "Start in" is another folder, drop an .hkx | Loads (hct finds win32.hko) |
| 2 | Open a bed sleep animation (float tracks, e.g. bed_leftsleep) | Loads; previously failed silently |
| 3 | Edit > Import / Ctrl+V / Animation > Import Animation before any export | Message "No ... has been exported yet", no crash |
| 4 | Edit > Export (Ctrl+E) on frame A, go to frame B, Edit > Import | Pose of A applied as offset at B |
| 5 | Set StartFrame (Ctrl+F) at S, go to E, Ctrl+V | Frame E = exported pose, S..E eased (Bezier) |
| 6 | Same as 5 with Animation > ImportFrame | Same result as Ctrl+V |
| 7 | Move slider to the last frame | Shows the last frame (not frame 0) |
| 8 | Set StartFrame, Delete Animation, Save, reopen | Frame count reduced, playback speed in game unchanged |
| 9 | Export Animation (S..E), go to another frame, Import Animation | Clip inserted after the current frame |
| 10 | Import Animation exported from a different skeleton (e.g. 97 vs 242 tracks) | Refused with a message |
| 11 | Undo / Redo after bone rotation (mouse and keys) | Works as before |
| 12 | File > Save, load the saved file in game | Plays as expected |

Clipboard files: `<exe folder>\tmp\pose_temp.dat`, `<exe folder>\tmp\anime_temp.dat`.

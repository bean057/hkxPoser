# hkxPoser (fork)

Skyrim SE pose / animation editor (C# WinForms, .NET Framework 4.8, SharpDX D3D11), forked from
opparco/hkxPoser. Work branch: `refactor`.

## Layout
- `hkxPoser/` editor (GUI). `Core/` = no-UI code shared with the CLI (`AnimOps`, `HavokTools`);
  `hka.cs` = animation/skeleton data (hkdump .bin format) and `Transform.Compose/SolvePatch`.
- `hkxPoserCli/` = `hkxposer-cli.exe`, JSON read/edit tool. Reference: `docs/cli.md`.
- `hkxPoser/photo/*.py` + `Core/ImagePose.cs` = photo -> pose (`image-pose`, Pose > Pose from Image); the
  SAM 3D Body model is installed separately (docs/cli.md "Pose from a photo").
- `Core/HandOps.cs` = finger bend limits and hands on the floor (Pose > Fix Fingers, cli `finger_limit` / `finger_floor`).
- `Core/LimbOps.cs` = two-bone IK (cli `ik`, Ctrl + left-drag on a hand / foot / elbow / knee in the viewer);
  `Core/ContactOps.cs` = seat height and floor (Pose > Fix Contacts, cli `seat` / `floor`).
- `tests/` round-trip test (`run-roundtrip.ps1`), manual GUI checklist.
- `scripts/build-release.ps1` builds Release and deploys exe + cli to `D:\util\hkxPoser-sse-002`
  (refuses while the editor runs there).

## Build / test
- MSBuild (VS 2022): `hkxPoser.sln /p:Configuration=Debug`. Old-style csproj: add new .cs files to
  the csproj by hand (the CLI links shared files from `hkxPoser\`).
- `tests\run-roundtrip.ps1` (selftest + 5 sample files) after touching `hka.cs` or `Core\`.
- Debug output folder `Debug\` holds bin\ (Havok tools), resources\, data\ for running locally.

## Editing animations with the CLI
Use `hkxposer-cli` (installed: `D:\util\hkxPoser-sse-002\hkxposer-cli.exe`, dev: `Debug\hkxposer-cli.exe`)
instead of the GUI when asked to inspect or change an animation:
- `image-pose photo.jpg -o out.hkx` makes a pose from a photo; refine it with `--work` (`pose.json` on `base.bin`).
- `info`, `pose --frame N`, `track --bone X`, `diff --frame A --frame2 B` to understand it;
  `apply in.hkx edits.json -o out.hkx` to change it.
- `render in.hkx -o x.png --frames ...` draws the skeleton (front/side/top); `--ghost original.hkx`
  overlays the original; `--mesh` renders the body. Read the PNG to check a pose or an edit visually
  before reporting it done. Conventions (Z up, +Y forward, +X right,
  Euler order, units ≈ 70/m) are in `docs/cli.md` and in every `pose` output.
- Props (walls, stools, bars, furniture) for checking contact: write a `<anim>.scene.xml` and pass
  `render --scene`; vanilla meshes come from the game BSAs via `props list / extract / info`
  (docs/cli.md "Scenes"). Furniture markers align the character root by X/Y and heading only.
- Never overwrite the user's source animation: write to a new file. Work in `.bin` between steps
  (lossless); `.hkx` output loses up to ~3° (hkconv compression).
- Show the result in the editor with `hkxPoser.exe out.hkx` (F5 reloads after another apply).

## Havok tool quirks
- hct.exe needs win32.hko / amd64.hko in its working directory (tool root).
- Do not start the tools with PowerShell `Start-Process` (crash 0xC0000417); use the call operator.

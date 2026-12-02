# CrispShot

This page covers what CrispShot is, what it does, how to get and build it, and where to find the
detailed guides. For day-to-day use, read the [user guide](docs/USER-GUIDE.md). For an IT or
security review, read [SECURITY.md](docs/SECURITY.md).

CrispShot is a screenshot, annotation and screen-recording tool for Windows with a main window you
can pin to the taskbar, and an icon in the notification area that keeps your shortcuts ready. It was built for consultants on managed corporate laptops, where
ShareX is blocked and Snipping Tool is the only approved option but is too limited for
documentation work. It is a single portable `CrispShot.exe`: no installer, no admin rights, no
network access.

## Features

- Capture a region, a window or the full screen, with window detection, a magnifier and a colour
  picker.
- Every capture is copied to the clipboard, saved as PNG (or JPG) and opens in the main window,
  ready to mark up and copy (Enter copies and minimises the window). Or choose a small preview
  instead, with copy, edit, pin, save as, open folder and drag-out.
- The main window: large capture buttons with their shortcuts on the left, the current screenshot
  with its editing tools on the right, recent captures along the bottom. Earlier screenshots of
  the session stay editable, and their files are kept up to date with the markup.
- Annotation tools: arrows, lines, rectangles, ellipses, text, numbered steps, highlighter, pen,
  crop, and redaction by pixelate, blur or solid fill. Everything stays editable, with unlimited
  undo.
- Screen recording to MP4 (H.264, using the encoder built into Windows) or GIF, with pause and a
  countdown. Video only, no audio.
- Scrolling capture of long pages, stitched into one tall image.
- Grab text from the screen with the offline text recognition built into Windows.
- Pin an image as an always-on-top window.
- Rebindable global shortcuts, light and dark mode, and a portable mode that keeps settings next to
  the exe.

## Get it

1. Download `CrispShot.exe` from this repository's Releases page. Each release also lists the
   file's SHA-256 hash; see [Publishing a release](#publishing-a-release) for how to check it.
   To pass it on to someone else, share `CrispShot-<version>.zip` from the same page: it holds the
   exe, a quick-start `README.txt` and the checksum file.
2. Put it in a folder you own, for example `Documents\Tools`, and run it. No installation and no
   admin rights are needed. The main window opens; to keep it handy, right-click its taskbar
   button and choose **Pin to taskbar**. To add it to the Start menu, turn on Settings, General,
   **Show in Start menu** (off by default). Closing the window leaves CrispShot running in the
   notification area.
4. To update, start the new `CrispShot.exe`. It asks the running older copy to close and takes its
   place, including the Start with Windows entry and the Start menu shortcut; then delete the old
   exe. See the [user guide](docs/USER-GUIDE.md#update-crispshot).
3. The exe is not code-signed, so Windows SmartScreen may warn the first time. Select
   **More info**, then **Run anyway**. See the [user guide](docs/USER-GUIDE.md#first-run) for
   details.

CrispShot needs Windows 10 or 11 with .NET Framework 4.8, which is part of Windows 10 version 1903
and later.

## Default shortcuts

| Action | Shortcut |
|---|---|
| Capture region | Ctrl+PrtScn |
| Quick capture (copy and save without opening the window) | Ctrl+Shift+PrtScn |
| Capture active window | Alt+PrtScn |
| Capture full screen (monitor under the pointer) | Shift+PrtScn |

Recording, scrolling capture and text grab have no shortcut by default. Start them from the main
window or the tray menu, or press R, S or T while selecting a region. Every shortcut can be
changed: select **Change shortcuts** in the main window (Settings, Hotkeys).

## Is it safe?

CrispShot has no network code: no uploads, no update checks, no telemetry. It uses no keyboard or
mouse hooks, never asks for elevation, and writes only to your captures folder, its own settings
and log folders, one registry value under HKCU (only if you turn on Start with Windows) and one
Start menu shortcut (only if you turn on Show in Start menu). Tests
in this repository check the built exe for networking and hook imports on every build.
[SECURITY.md](docs/SECURITY.md) lists every file, registry value and Windows API the app uses and
explains how to verify the claims yourself.

Current test status: the app is built and unit-tested on Linux and on a GitHub-hosted Windows
Server 2025 runner. On that runner the built-in self-test (36 checks) passes on a real desktop,
including MP4 and GIF recording, scrolling capture, text recognition, the selection overlay and
the editor's exported image and the main window. It has not yet been confirmed on a physical laptop, on mixed-DPI
multi-monitor setups, under corporate endpoint protection, on Windows 10, or on ARM64.

## Build from source

You need the .NET SDK 10 (pinned in `global.json`).

- Linux: `./build.sh` builds the exe and runs the unit tests and guards. It installs the SDK first
  if `dotnet` is missing. Output: `.artifacts/bin/CrispShot/release/CrispShot.exe`.
- Windows: `dotnet build src/CrispShot/CrispShot.csproj -c Release --artifacts-path .artifacts`,
  then `dotnet test tests/CrispShot.Core.Tests/CrispShot.Core.Tests.csproj -c Release` with the
  environment variable `CRISPSHOT_EXE` set to the built exe so the guard tests run.
- Self-test on Windows: `CrispShot.exe --selftest <dir> [--filter <text>]` runs the built-in
  checks on the real desktop and writes `report.md`, `report.json` and `snapshots\*.png` to
  `<dir>`. It uses its own settings and captures folder inside `<dir>`.

## Publishing a release

Releases are published by the repository owner; no automation creates tags or releases.

1. On GitHub, open **Releases**, then **Draft a new release**.
2. Under **Choose a tag**, type a new tag starting with `v` (for example `v0.1.0`) and create it on
   publish. Add a title and notes, then select **Publish release**.
3. The new tag starts the `build` workflow. It builds the exe, runs the unit tests, guards and the
   self-test, and only if all of them pass attaches `CrispShot-<version>.zip`, `CrispShot.exe` and
   `CrispShot.exe.sha256` to the release and adds the SHA-256 hash to its notes. If the files do not appear, the run in the
   **Actions** tab shows which step failed.

To check a download, a recipient runs this in PowerShell in the download folder and compares the
result with the hash in the release notes or in `CrispShot.exe.sha256` (letter case does not
matter):

```powershell
Get-FileHash CrispShot.exe -Algorithm SHA256
```

## Microsoft Store package

The same exe can be published to the Microsoft Store as an MSIX package. The Store signs it, so
Windows shows no SmartScreen warning. [docs/STORE.md](docs/STORE.md) covers the Partner Center
setup, how to build and try the package, and what to put in the Store listing. Every CI build also
produces the package as the `CrispShot-msix` artifact.

## Repository layout

```
src/CrispShot/          the app (C#, .NET Framework 4.8, WPF and WinForms)
  Core/                 platform-neutral logic, also compiled into the tests
  Native/ Platform/     Win32 declarations and Windows services
  Shell/                startup, actions, default shortcuts, tray, capture pipeline
  Features/             Overlay, Toast, Pin, Editor, Recording, Scrolling, Ocr, Settings
  SelfTest/             the --selftest harness
tests/CrispShot.Core.Tests/   unit tests and guard tests (xunit)
packaging/              MSIX manifest, Store identity and logos (Microsoft Store copy)
tools/                  icon and Store logo generators, MSIX packaging script, build helpers
docs/                   PLAN.md (spec), USER-GUIDE.md, SECURITY.md, STORE.md, QUICK-START.txt
.github/workflows/build.yml   CI: build, tests, self-test, release on a v* tag
```

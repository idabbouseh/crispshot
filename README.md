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
  the session stay editable, and their files are kept up to date with the markup. An image you
  opened from another folder is only changed when you press Save.
- Annotation tools: arrows, lines, rectangles, ellipses, text, numbered steps, highlighter, pen,
  crop, and redaction by pixelate, blur or solid fill. Everything stays editable, with unlimited
  undo. Choose the tool, colour and size the editor starts with, keep three presets one click (or
  Shift+1 to 3) away, pick colours with keys 1 to 8, and cover e-mail addresses, phone numbers and
  long numbers with one **Hide sensitive text** click.
- Screen recording to MP4 (H.264, using the encoder built into Windows) or GIF, with pause and a
  countdown. Video only, no audio.
- Scrolling capture of long pages, stitched into one tall image.
- Grab text from the screen with the offline text recognition built into Windows.
- Pin an image as an always-on-top window.
- Guide Builder: record a task step by step (a shortcut per step, or optionally every mouse
  click) and get an editable how-to guide or test-evidence pack, with a click marker and an
  auto-written title per step. Edit, reorder and annotate the steps, check every screenshot for
  email addresses, phone numbers, long numbers and your own words, hide them with one click, and
  export to Word, PowerPoint, a web page, Markdown, or paste into Word or Outlook. Fully offline;
  guides save as `.crispguide` files.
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

### Microsoft Store edition

The same exe is also packaged for the Microsoft Store (MSIX). The Store signs it, so there is no
SmartScreen warning, and the Store installs updates; CrispShot itself still has no network code.
Differences from the portable exe:

- **Start with Windows** uses the package's startup task instead of the HKCU `Run` value. If you
  turned CrispShot off in Windows Settings > Apps > Startup (or your organization's policy did),
  the switch in CrispShot is greyed out with a line saying where to change it.
- Windows adds the Start menu entry, so there is no **Show in Start menu** option, and the Store
  copy never takes over from a running portable copy.
- No portable mode: settings and logs go to the package's own storage (Windows redirects
  `%APPDATA%` and `%LOCALAPPDATA%`); captures still go to `Pictures\CrispShot`.
- About shows "Microsoft Store edition". From a command line, `crispshot` starts it with the same
  arguments as the exe (for example `crispshot capture region`).

The privacy policy is [docs/PRIVACY.md](docs/PRIVACY.md). How the package is built and submitted:
[docs/STORE-SUBMISSION.md](docs/STORE-SUBMISSION.md).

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
mouse hooks (only while you record a guide with click capture switched on does it receive mouse
button events, never typing), never asks for elevation, and writes only to your captures folder, its own settings
and log folders, one registry value under HKCU (only if you turn on Start with Windows) and one
Start menu shortcut (only if you turn on Show in Start menu). Tests
in this repository check the built exe for networking and hook imports on every build.
[SECURITY.md](docs/SECURITY.md) lists every file, registry value and Windows API the app uses and
explains how to verify the claims yourself.

Current test status: the app is built and unit-tested on Linux and on a GitHub-hosted Windows
Server 2025 runner. On that runner the built-in self-test (52 checks) passes on a real desktop,
including the Guide Builder, MP4 and GIF recording, scrolling capture, text recognition, the selection overlay and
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

Every build also makes the Store package: the artifact `CrispShot-<version>-store` holds the
unsigned `CrispShot-<version>.msix` to upload in Partner Center. CI installs a test-signed copy
and runs the `Store.Packaged` self-test from it. The `.msix` is never attached to GitHub releases.

To check a download, a recipient runs this in PowerShell in the download folder and compares the
result with the hash in the release notes or in `CrispShot.exe.sha256` (letter case does not
matter):

```powershell
Get-FileHash CrispShot.exe -Algorithm SHA256
```

## Repository layout

```
src/CrispShot/          the app (C#, .NET Framework 4.8, WPF and WinForms)
  Core/                 platform-neutral logic, also compiled into the tests
  Native/ Platform/     Win32 declarations and Windows services
  Shell/                startup, actions, default shortcuts, tray, capture pipeline
  Features/             Overlay, Toast, Pin, Editor, Recording, Scrolling, Ocr, Settings
  SelfTest/             the --selftest harness
tests/CrispShot.Core.Tests/   unit tests and guard tests (xunit)
packaging/              Store (MSIX) manifest template and identity.json
tools/                  icon and Store image generator, make-msix.ps1, checks
docs/                   PLAN.md (spec), USER-GUIDE.md, SECURITY.md, QUICK-START.txt,
                        PRIVACY.md, STORE-LISTING.md, STORE-SUBMISSION.md
.github/workflows/build.yml   CI: build, tests, self-test, Store package, release on a v* tag
```

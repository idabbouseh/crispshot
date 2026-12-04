# CrispShot Pro: Microsoft Store listing text

Copy these fields into Partner Center (Store listings > English (United States)). Limits are the
Store's; every text here is within them. Steps for the whole submission, and the URLs of the
screenshots and listing images, are in [STORE-SUBMISSION.md](STORE-SUBMISSION.md).

## Product name

```
CrispShot Pro
```

This is the name reserved in Partner Center. It must match the package's display name exactly
(`displayName` in `packaging/identity.json`, which the build writes into the manifest's
`Properties/DisplayName` and `uap:VisualElements DisplayName`), so it is what Start and the Store
show. The app itself keeps calling itself CrispShot in its windows, tray menu and file names.

## Short description (under 100 characters)

```
Fast offline screenshots: annotate, grab text, record MP4/GIF and build step-by-step guides.
```

(92 characters.)

## Description (under 10,000 characters)

```
CrispShot Pro is a fast screenshot, annotation and screen-recording tool for Windows that works completely offline. Press a shortcut, select what you need, mark it up and paste it into Word, PowerPoint, Teams, Outlook or a ticket in seconds.

CAPTURE ANYTHING
• Region, window or full screen, with automatic window detection, a magnifier and a colour picker for pixel-perfect selections.
• Scrolling capture: scroll a long web page, document or list and get one tall, stitched image.
• Every capture is copied to the clipboard and saved as PNG or JPG, ready to paste.
• Works with multiple monitors and mixed display scaling.

MARK IT UP
• A built-in editor with arrows, lines, rectangles, ellipses, text, numbered steps, highlighter and pen.
• Crop, and hide sensitive details with pixelate, blur or a solid fill.
• Everything stays editable with unlimited undo. Press Enter to copy the finished image and get back to work.

GRAB TEXT FROM THE SCREEN
• Select any area and copy its text, even from images, videos and apps that do not let you select text.
• Uses the text recognition built into Windows, on your device.

RECORD YOUR SCREEN
• Record any area of the screen to MP4 (H.264) or an animated GIF.
• Pause and resume, with an optional countdown. Video only, no audio.

PIN TO SCREEN
• Pin any capture as an always-on-top window to compare, copy from or keep as a reference while you work.

GUIDE BUILDER
• Record a task step by step and get a finished how-to guide or test-evidence pack.
• Add a step with a shortcut, or let CrispShot capture a step on every mouse click (off by default; it never sees typing).
• Each step gets a click marker and an automatically written title you can edit.
• Check for sensitive data: CrispShot scans every step for email addresses, phone numbers, long numbers and your own list of words, and hides them across the whole guide in one go.
• Export to Word (.docx), PowerPoint (.pptx), a single web page, Markdown, or copy straight into Word or Outlook. Redactions are burned into every export.

PRIVATE BY DESIGN
• CrispShot has no network code at all: no uploads, no update checks, no telemetry, no ads, no accounts.
• Your captures and settings never leave your device unless you share them yourself.
• No keyboard hooks: shortcuts use the standard Windows hotkey API.

MADE FOR WINDOWS 11
• A clean, native Fluent look that follows light and dark mode and your accent colour.
• Lives in the notification area with your shortcuts always ready, and starts with Windows if you want it to.
• Starts quickly and uses no CPU while idle.

Start CrispShot from a command line with "crispshot", for example "crispshot capture region".
```

## Product features (7 bullets, each under 200 characters)

1. Capture a region, window or full screen, or a scrolling capture of long pages, copied and saved instantly.
2. Annotate with arrows, shapes, text, numbered steps and highlighter; redact with pixelate, blur or solid fill.
3. Grab text from anything on screen with the offline text recognition built into Windows.
4. Record your screen to MP4 or animated GIF, with pause and countdown.
5. Pin captures as always-on-top windows to keep references in view.
6. Guide Builder: record step-by-step guides, hide sensitive data automatically and export to Word or PowerPoint.
7. Fully offline: no network code, no telemetry, no accounts. Your captures stay on your device.

## Search terms (up to 7, each under 30 characters)

1. screenshot
2. snipping tool
3. screen capture
4. screen recorder
5. annotate
6. OCR
7. step recorder

## Category

Productivity. The Store has no subcategories for Productivity, so there is none to choose.

## What's new in this version (0.4.1)

```
First release in the Microsoft Store.
• Same app as the portable download, signed by Microsoft and kept up to date by the Store.
• Start with Windows now uses the Windows startup list, so you can also switch it in Settings > Apps > Startup.
• CrispShot appears in the Start menu automatically, and "crispshot" starts it from a command line.
• Includes the Guide Builder: step-by-step guides with sensitive-data redaction and Word and PowerPoint export.
```

## Other listing fields

| Field | Value |
|---|---|
| Copyright and trademark info | © 2026 A4 Labs LLC |
| Privacy policy URL | https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md |
| Website | https://a4labsllc.com |
| Support contact info | hello@a4labsllc.com |
| Additional system requirements | Windows 10 version 1809 or later. Keyboard and mouse. |

## Notes for certification

Paste into Submission options > Notes for certification (1,722 characters; the field takes 2,000):

```
CrispShot Pro (shown as "CrispShot" inside the app) is a free, offline screenshot, annotation and screen-recording tool. It is a classic Win32 desktop app (.NET Framework 4.8, WPF) packaged as a full-trust MSIX.

Why runFullTrust: the app must run as a full-trust desktop process to capture the screen (GDI screen capture of any monitor and window), to register system-wide keyboard shortcuts with RegisterHotKey (for example Ctrl+PrtScn to start a capture from any app; no keyboard hooks are used), to show its notification-area (tray) icon, and to encode recordings with Media Foundation. It uses no other restricted capability and declares no network capability.

Fully offline: the app contains no network code at all (no uploads, update checks, telemetry, ads or accounts). Captures and settings stay on the device.

Startup task: "Start with Windows" uses the manifest's StartupTask (disabled by default) and is only turned on by the user in Settings.

How to test: no account or sign-in is needed. Start "CrispShot Pro" from Start; the main window opens and the CrispShot icon appears in the notification area (tray). To start a capture, press Ctrl+PrtScn (the default shortcut; PrtScn alone stays with Windows' Snipping Tool unless the tester assigns it in Settings > Hotkeys), or click the tray icon (a left click starts a region capture), or click "Capture region" in the main window. Drag a rectangle; the capture is copied to the clipboard and opens in the editor. The tray icon's menu offers window, full-screen and scrolling capture, screen recording, text grab and Settings.

Privacy: the app collects and transmits nothing. Privacy policy: https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md
```

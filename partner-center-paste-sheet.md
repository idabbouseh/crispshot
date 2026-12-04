# CrispShot Pro: Partner Center paste sheet

Product **9P1KHD5Z3DSW**. Partner Center: https://partner.microsoft.com/en-us/dashboard/products/9P1KHD5Z3DSW/overview

Go through the sections in this order. Text blocks are copied word for word from `docs/STORE-LISTING.md` on `main` (commit `045f6c9`), so each one can be pasted as-is. Items marked **DECIDE** are yours to choose; items marked **HANDOFF** need checking against the handoff doc.

## 0. Before you start

| Check | Status |
|---|---|
| Package identity in the repo matches the Partner Center values (`A4Labs.CrispShotPro`, `CN=3928935A-487E-4044-B3D8-3B81336B2285`, `A4 Labs`, `CrispShot Pro`) | OK. `packaging/identity.json` on `main` |
| Version | `0.4.1` in `Directory.Build.props`, so the package is **0.4.1.0** |
| Build run 47376594279 | `success`, built from `main` at `045f6c9` (the current head) |
| Store artifact `CrispShot-0.4.1-store` (ID 15863830238, about 716 KB) | Available until 2027-03-04 |
| Manifest template | x64, `Windows.Desktop` min 10.0.17763.0, `runFullTrust` only, StartupTask disabled by default, `crispshot` alias, `en-us` |
| Screenshots on `ci-results` (from the same run, 47376594279) | All 5 present, each 1920 x 1080 |
| Store logos on `main` | 300x300, 1080x1080, 720x1080, 1920x1080. All present at the right sizes |
| Privacy policy URL | Loads (HTTP 200) |
| Website https://a4labsllc.com | **NOT CHECKED.** This container can't reach it. Open it yourself and make sure it loads |

**Download the package (needs your GitHub sign-in):** https://github.com/idabbouseh/crispshot/actions/runs/47376594279/artifacts/15863830238
Unzip it to get `CrispShot-0.4.1.msix`. **Do not sign it.** The Store signs it after certification.

Start the submission at **Apps and games > CrispShot Pro > Start your submission**.

---

## 1. Pricing and availability

| Field | Value |
|---|---|
| Markets | All markets (the default) |
| Visibility | Public audience, discoverable in the Store |
| Schedule | As soon as possible after certification (**DECIDE** if you want a specific date) |
| Base price | **Free** |
| Free trial | No free trial |
| Sale pricing | None |
| Organizational licensing | Leave "Store-managed (online) volume licensing" **checked** |

## 2. Properties

| Field | Value |
|---|---|
| Category | **Productivity** (no subcategory) |
| Privacy policy URL | `https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md` |
| Website | `https://a4labsllc.com` |
| Support contact info | `hello@a4labsllc.com` |
| Does this product access, collect, or transmit personal information? | **No** |
| "Tested to meet accessibility guidelines" | **DECIDE.** Check it only if you have actually tested accessibility. Otherwise leave it unchecked |
| "Depends on non-Microsoft drivers or NT services" | Unchecked |
| Removable storage / OneDrive backup | Leave at defaults |
| System requirements, Minimum | Keyboard, Mouse |
| System requirements, Recommended | Nothing extra |

## 3. Age ratings (IARC questionnaire)

Category: **Utility, productivity, communication or other** (not a game).

| Question (wording varies) | Answer |
|---|---|
| Browser or search engine? | No |
| Social networking, messaging or communication? | No |
| Users interact or exchange content with other users? | No (captures are saved locally) |
| Shares the user's physical location with others? | No |
| Purchase of digital goods? | No |
| Violence, sex, nudity, drugs, alcohol, tobacco, gambling, crude humour (all content questions) | No |
| Unrestricted internet access or web content? | No |
| Collects or shares personal information? | No |

Expected result: the lowest rating everywhere (ESRB Everyone, PEGI 3, IARC 3+). If any rating comes back higher, stop and check the answers before going on.

## 4. Packages

1. Drag in `CrispShot-0.4.1.msix`.
2. Wait for validation. If it reports an identity or display name mismatch, **stop**: a value in `identity.json` differs from Product identity.
3. Device families: **Windows 10/11 Desktop only**. Leave the others unchecked.
4. Partner Center will flag the **runFullTrust** restricted capability. If it shows a box asking why the app needs it, paste:

```
CrispShot Pro must run as a full-trust desktop process to capture the screen (GDI screen capture of any monitor and window), to register system-wide keyboard shortcuts with RegisterHotKey (for example Ctrl+PrtScn to start a capture from any app; no keyboard hooks are used), to show its notification-area (tray) icon, and to encode recordings with Media Foundation. It uses no other restricted capability and declares no network capability.
```

## 5. Store listings: English (United States)

### Product name
```
CrispShot Pro
```

### Description (2,671 characters, limit 10,000)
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

### What's new in this version (452 characters)
```
First release in the Microsoft Store.
• Same app as the portable download, signed by Microsoft and kept up to date by the Store.
• Start with Windows now uses the Windows startup list, so you can also switch it in Settings > Apps > Startup.
• CrispShot appears in the Start menu automatically, and "crispshot" starts it from a command line.
• Includes the Guide Builder: step-by-step guides with sensitive-data redaction and Word and PowerPoint export.
```

### Product features (one per box, in this order)

1. (106 chars)
```
Capture a region, window or full screen, or a scrolling capture of long pages, copied and saved instantly.
```

2. (109 chars)
```
Annotate with arrows, shapes, text, numbered steps and highlighter; redact with pixelate, blur or solid fill.
```

3. (87 chars)
```
Grab text from anything on screen with the offline text recognition built into Windows.
```

4. (68 chars)
```
Record your screen to MP4 or animated GIF, with pause and countdown.
```

5. (65 chars)
```
Pin captures as always-on-top windows to keep references in view.
```

6. (110 chars)
```
Guide Builder: record step-by-step guides, hide sensitive data automatically and export to Word or PowerPoint.
```

7. (93 chars)
```
Fully offline: no network code, no telemetry, no accounts. Your captures stay on your device.
```


### Screenshots (Desktop, upload in this order, no captions needed)

1. https://raw.githubusercontent.com/idabbouseh/crispshot/ci-results/store-screenshots/01-editor.png
2. https://raw.githubusercontent.com/idabbouseh/crispshot/ci-results/store-screenshots/02-capture-overlay.png
3. https://raw.githubusercontent.com/idabbouseh/crispshot/ci-results/store-screenshots/03-guide-builder.png
4. https://raw.githubusercontent.com/idabbouseh/crispshot/ci-results/store-screenshots/04-settings-shortcuts.png
5. https://raw.githubusercontent.com/idabbouseh/crispshot/ci-results/store-screenshots/05-grab-text.png

Partner Center needs the files on disk: open each link, then save the image (right-click > Save image as).

### Store logos

| Field | File |
|---|---|
| 1:1 app tile icon, 300 x 300 | https://raw.githubusercontent.com/idabbouseh/crispshot/main/packaging/store-images/tile-icon-300.png |
| 1:1 box art, 1080 x 1080 | https://raw.githubusercontent.com/idabbouseh/crispshot/main/packaging/store-images/tile-icon-1080.png |
| 2:3 poster art, 720 x 1080 (optional) | https://raw.githubusercontent.com/idabbouseh/crispshot/main/packaging/store-images/poster-720x1080.png |
| 16:9 Super hero art, 1920 x 1080 (optional) | https://raw.githubusercontent.com/idabbouseh/crispshot/main/packaging/store-images/hero-1920x1080.png |

### Short description (92 characters)
```
Fast offline screenshots: annotate, grab text, record MP4/GIF and build step-by-step guides.
```

### Search terms (one per box)

1. `screenshot`
2. `snipping tool`
3. `screen capture`
4. `screen recorder`
5. `annotate`
6. `OCR`
7. `step recorder`

### Remaining listing fields

| Field | Value |
|---|---|
| Copyright and trademark info | `© 2026 A4 Labs LLC` |
| Additional system requirements | `Windows 10 version 1809 or later. Keyboard and mouse.` |
| Short title | leave empty |
| Voice title | leave empty |
| Additional license terms | leave empty (the standard Store license applies) |

## 6. Submission options: Notes for certification (1,721 characters, limit 2,000)

```
CrispShot Pro (shown as "CrispShot" inside the app) is a free, offline screenshot, annotation and screen-recording tool. It is a classic Win32 desktop app (.NET Framework 4.8, WPF) packaged as a full-trust MSIX.

Why runFullTrust: the app must run as a full-trust desktop process to capture the screen (GDI screen capture of any monitor and window), to register system-wide keyboard shortcuts with RegisterHotKey (for example Ctrl+PrtScn to start a capture from any app; no keyboard hooks are used), to show its notification-area (tray) icon, and to encode recordings with Media Foundation. It uses no other restricted capability and declares no network capability.

Fully offline: the app contains no network code at all (no uploads, update checks, telemetry, ads or accounts). Captures and settings stay on the device.

Startup task: "Start with Windows" uses the manifest's StartupTask (disabled by default) and is only turned on by the user in Settings.

How to test: no account or sign-in is needed. Start "CrispShot Pro" from Start; the main window opens and the CrispShot icon appears in the notification area (tray). To start a capture, press Ctrl+PrtScn (the default shortcut; PrtScn alone stays with Windows' Snipping Tool unless the tester assigns it in Settings > Hotkeys), or click the tray icon (a left click starts a region capture), or click "Capture region" in the main window. Drag a rectangle; the capture is copied to the clipboard and opens in the editor. The tray icon's menu offers window, full-screen and scrolling capture, screen recording, text grab and Settings.

Privacy: the app collects and transmits nothing. Privacy policy: https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md
```

## 7. Stop here

Before you click **Submit to the Store**, check that every section on the submission overview page shows **Complete**, and read any warnings it shows.

## Warnings and open decisions

1. **Search term "snipping tool": DECIDE.** "Snipping Tool" is the name of Microsoft's own app. Store policy doesn't allow search terms that are other products' names or trademarks, so this term could get the submission rejected or removed in certification. Lower-risk replacements: `snip`, `screen snip` or `screenshot tool`.
2. **Accessibility declaration: DECIDE** (see section 2). Only check it if you have tested accessibility.
3. **Website not verified.** Make sure https://a4labsllc.com loads before you submit. Certification reviewers do open it.
4. **Company name differs between places (informational).** The publisher display name is `A4 Labs`, while the copyright line and privacy policy say `A4 Labs LLC`. This is normal and allowed. Change it only if you want them to match.
5. **English-only listing in all markets (informational).** This is allowed. The listing shows in English everywhere.
6. **HANDOFF:** I haven't seen the handoff doc yet. Anything in it that differs from this sheet takes precedence; paste it and I'll reconcile.


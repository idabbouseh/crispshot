# Publishing CrispShot to the Microsoft Store

This covers getting CrispShot into the Microsoft Store under the A4 Labs developer account, from
Partner Center setup to submission and updates. The Store copy is the same `CrispShot.exe` inside
an MSIX package. [SECURITY.md](SECURITY.md#microsoft-store-copy) lists how it differs from the
portable exe.

## 1. Reserve the name and copy the package identity (once)

1. In [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview), go to
   **Apps and games**, then **+ New product**, then **MSIX or PWA app**, and reserve **CrispShot**.
2. Open the new product, then **Product management**, then **Product identity**. Copy these
   three values into [`packaging/store-identity.json`](../packaging/store-identity.json) exactly
   as shown, and commit:

   | Partner Center | `store-identity.json` |
   |---|---|
   | Package/Identity/Name | `Name` |
   | Package/Identity/Publisher (starts with `CN=`) | `Publisher` |
   | Package/Properties/PublisherDisplayName | `PublisherDisplayName` |

Until `Name` and `Publisher` are filled in, every build makes a local test package
(`*-dev.msix`), and Partner Center rejects it.

## 2. Build the package

- **From CI:** every run of the `build` workflow uploads the `CrispShot-msix` artifact. With the
  identity filled in, it holds `CrispShot_<version>.0_x64.msix`, ready to upload.
- **Locally, on Windows with the Windows 10/11 SDK installed:**

  ```powershell
  dotnet build src/CrispShot/CrispShot.csproj -c Release --artifacts-path .artifacts
  pwsh tools/package-msix.ps1
  ```

  The package is written to `.artifacts/msix/`. It is not signed: Partner Center signs Store
  packages itself.

The version comes from `<Version>` in `Directory.Build.props` (for example `0.3.0` becomes
package version `0.3.0.0`). Every submission must have a higher version than the last one.

The logos in `packaging/Assets` are generated from the app icon by
`python3 tools/make-store-assets.py`. Run it again if the icon changes.

## 3. Try the Store copy before submitting

1. Turn on **Developer Mode** in Windows Settings (**System**, then **For developers**).
2. Build the exe, then run:

   ```powershell
   pwsh tools/package-msix.ps1 -Dev -Register
   ```

   This installs the package for your user without signing it. Remove it later from
   **Settings > Apps** like any other app.
3. Check:
   - [ ] CrispShot is in the Start menu, opens, and pins to the taskbar as one button.
   - [ ] **About** shows "Microsoft Store" in the Build line. Its settings and log paths are under
         `%LOCALAPPDATA%\Packages\...`.
   - [ ] If you used the portable exe before, your shortcuts and captures folder carried over.
   - [ ] **Settings > General** has no "Show in Start menu" option.
   - [ ] Turn **Start with Windows** on, then sign out and back in. CrispShot starts in the
         notification area without opening its window. Task Manager > Startup apps lists it.
   - [ ] Turn it off in Task Manager, then try to turn it on in CrispShot. You should see a message
         that points you to Task Manager.
   - [ ] The taskbar button's right-click tasks (Capture region and the others) work.
   - [ ] `crispshot capture region` works from a new command prompt.
   - [ ] After uninstalling, `%LOCALAPPDATA%\Packages\<package>` is gone and your captures remain.

## 4. Submit

In Partner Center, open CrispShot and start a submission:

- **Pricing and availability:** markets, and Free or a price. A paid app needs the account's
  payout and tax profile first.
- **Properties:** category **Productivity** (or **Utilities & tools**). **Privacy policy URL:**
  required. Use a page on a4labsllc.com; a draft is below.
- **Age ratings:** complete the questionnaire. CrispShot has no user-generated content shared
  online, no chat and no purchases.
- **Packages:** upload the `.msix` from step 2. Not the `*-dev.msix`.
- **Store listings:** description, at least one screenshot (1366×768 or larger; 1920×1080
  recommended), and the features below.
- **Submission options, Notes for certification:** paste the text below.

### Notes for certification (draft)

> CrispShot is a desktop screenshot, annotation and screen-recording tool (.NET Framework 4.8,
> WPF). It needs runFullTrust because it is a Win32 desktop app: it captures the screen with GDI,
> registers global hotkeys (RegisterHotKey), shows an icon in the notification area, and drives
> scrolling capture with SendInput. It makes no network connections and declares no network
> capability. To test: start CrispShot, then select Capture region in the main window, or press
> Ctrl+PrtScn, and drag over part of the screen. The capture opens in the editor. No account or
> sign-in is needed.

If the default shortcuts in the README change, update the shortcut in this text too.

### Listing text (draft)

**Short description:** Fast, offline screenshots, annotations and screen recordings for Windows.

**Description:**

> CrispShot captures a region, a window or the whole screen, and lets you mark it up right away:
> arrows, boxes, text, numbered steps, highlighter, and blur or pixelate to hide sensitive
> details. Every capture is copied to the clipboard and saved, ready to paste into documents,
> tickets and chats.
>
> It also records the screen to MP4 or GIF, captures long scrolling pages as one image, grabs
> text from anything on screen with Windows' built-in offline text recognition, and pins images
> as always-on-top windows.
>
> CrispShot works fully offline: no account, no uploads, no telemetry, no update checks. Your
> captures stay on your PC.

**Features:** (up to 20)
- Region, window and full-screen capture with window detection and a magnifier
- Editable annotations: arrows, shapes, text, numbered steps, highlighter, pen, crop
- Redact with pixelate, blur or solid fill
- Screen recording to MP4 or GIF, with pause and countdown
- Scrolling capture of long pages
- Copy text from the screen (offline OCR)
- Pin a capture as an always-on-top window
- Rebindable global shortcuts, light and dark mode
- Works fully offline; nothing leaves your PC

### Privacy policy (draft for a4labsllc.com/privacy)

> **CrispShot privacy policy**
>
> CrispShot, by A4 Labs LLC, does not collect, transmit or share any personal information. The
> app makes no network connections. Screenshots, recordings, recognised text and settings are
> stored only on your device, in folders you can see and delete. A4 Labs receives no usage data,
> crash reports or telemetry. Questions: hello@a4labsllc.com.

Certification usually takes a few business days. Partner Center emails the account when it is
done, with the reasons if anything fails.

## 5. Updates

1. Raise `<Version>` in `Directory.Build.props`.
2. Merge to `main`. The `build` workflow's `CrispShot-msix` artifact is the new package.
3. In Partner Center, start a new submission (or **Update** on the existing one) and replace the
   package under **Packages**. Store users get the update automatically.

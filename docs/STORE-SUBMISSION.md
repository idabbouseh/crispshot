# Submitting CrispShot to the Microsoft Store

Step-by-step for the owner, in Partner Center (https://partner.microsoft.com/dashboard). The
developer account is approved and the product is reserved (Store ID **9P1KHD5Z3DSW**). What the
package contains and how it is built: [SECURITY.md, Microsoft Store edition](SECURITY.md#microsoft-store-edition).
Listing text to paste: [STORE-LISTING.md](STORE-LISTING.md).

## 1. Copy the three identity values into the repository (once)

The package's identity must match the reserved product exactly, or the upload is rejected.

1. In Partner Center open **Apps and games**, then **CrispShot**.
2. In the left menu open **Product management**, then **Product identity**.
3. Copy these three values into `packaging/identity.json`, replacing the placeholders:

   | Partner Center field | `identity.json` key | Looks like |
   |---|---|---|
   | Package/Identity/Name | `name` | `A4LabsLLC.CrispShot` (letters, digits, dots, hyphens) |
   | Package/Identity/Publisher | `publisher` | `CN=` followed by a GUID, for example `CN=1A2B3C4D-...` |
   | Package/Properties/PublisherDisplayName | `publisherDisplayName` | `A4 Labs` (or as Partner Center shows it) |

   Copy them character for character, including `CN=` and the letter case. You may delete the
   `_comment` line.
4. Commit to `main` (or merge a pull request). The `build` workflow runs. While the values are
   still placeholders, the "Make Store package" step shows a warning; with real values it does
   not.

## 2. Get the package

1. Open the repository's **Actions** tab, then the latest green **build** run on `main`.
2. Under **Artifacts**, download **CrispShot-<version>-store**. Unzip it: it holds
   `CrispShot-<version>.msix`.
3. Do not sign it. The Store signs the package after certification. (The build has already
   installed a test-signed copy on Windows and run the `Store.Packaged` self-test from it; the
   job summary shows the report.)

The package version is the app version from `Directory.Build.props` with `.0` added (for example
`0.4.1` becomes `0.4.1.0`); the Store requires the last part to be 0. Every later submission
needs a higher version, so bump `<Version>` before building an update.

## 3. Create the submission

In **Apps and games > CrispShot**, select **Start your submission** (later: **Update** on the
current submission). Then fill in each section below.

### Pricing and availability

- **Markets:** all markets (the default). The app has no online features and English UI only;
  an English-only listing can still be offered everywhere.
- **Visibility:** Public audience, discoverable in the Store.
- **Schedule:** as soon as possible after certification (or a date of your choice).
- **Pricing:** **Free**. No free trial, no sale pricing.
- **Organizational licensing:** leave "Make my app available to organizations with Store-managed
  (online) volume licensing" checked, so IT departments can deploy it through the Store for
  Business tools or Intune.

### Properties

- **Category:** Productivity. No subcategory.
- **Privacy policy URL:** `https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md`
- **Website:** `https://github.com/idabbouseh/crispshot`
- **Support contact info:** `hello@a4labsllc.com`
- **Product declarations:** check "This app has been tested to meet accessibility guidelines"
  only if you have done so; leave "This app depends on non-Microsoft drivers or NT services"
  unchecked (it does not). Leave "allow installation on removable storage" and "OneDrive backup"
  at their defaults.
- **System requirements:** Minimum hardware: keyboard and mouse. Recommended: nothing extra.
- **Does this product access, collect, or transmit personal information?** **No.**

### Age ratings (IARC questionnaire)

Choose the category **Utility, productivity, communication or other** (not a game). Answer:

| Question (wording varies slightly) | Answer |
|---|---|
| Is this a browser or search engine app? | No |
| Is this a social networking, messaging or communication app? | No |
| Does the app allow users to interact or exchange content with other users (chat, sharing, user-generated content visible to others)? | No. Captures are saved locally; the user shares them with other apps themselves. |
| Does the app share the user's current physical location with other users? | No |
| Does the app allow users to purchase digital goods? | No |
| Does the app contain or promote violence, sex, nudity, drugs, alcohol, tobacco, gambling or crude humour? | No (all content questions) |
| Does the app contain unrestricted internet access or let users view web content? | No |
| Does the app collect or share personal information? | No |

The expected result is the lowest rating in every region (for example ESRB Everyone, PEGI 3,
IARC 3+).

### Packages

1. Drag `CrispShot-<version>.msix` into the upload area.
2. Partner Center validates it. If it reports an identity mismatch, step 1 was not done or a value
   differs; fix `identity.json`, let the build run, and upload the new artifact.
3. **Device families:** Windows 10/11 Desktop only (the manifest's `Windows.Desktop`, minimum
   version 10.0.17763.0). Leave the others unchecked.
4. Partner Center notes the **runFullTrust** restricted capability; it is explained to the
   certification team in **Notes for certification** below.

The package is built for x64 and installs on x64 PCs and on Windows 11 ARM64 PCs (through x64
emulation; the .NET Framework app itself then runs natively).

### Store listings

Open **English (United States)** and paste the fields from [STORE-LISTING.md](STORE-LISTING.md):
Description, What's new in this version, Product features (the 7 bullets), Short description,
Search terms, Copyright and trademark info, Additional system requirements. Leave "Short title",
"Voice title" and "Additional license terms" empty (the standard Store license applies).

**Screenshots** (Desktop): at least one is required, PNG, 1366 x 768 or larger (1920 x 1080 is a
good size), no more than 50 MB each, up to 10. Suggested set, captured on a real Windows 11 PC at
1920 x 1080 with sample content (no real customer data):

1. The main window with an annotated screenshot: arrows, a numbered step, a highlighted area and
   a pixelated field.
2. The region overlay mid-selection, showing the magnifier and window detection.
3. A text grab: the result window next to the area it was read from.
4. The Guide Builder's guide view with several steps and the sensitive-data check listing matches.
5. A Word document exported from a guide, open in Word.
6. The screen-recording bar during a recording.
7. Settings in dark mode.

The self-test snapshots on the `ci-results` branch (`snapshots/`) are useful to choose layouts and
check the dark theme, but they come from a server runner at 96 dpi with test content; take the
final screenshots on a real PC. `store-package/snapshots/store-main-window.png` and
`store-package/snapshots/store-about.png` show the installed Store edition itself.

Optional: **Store logos** (a 1:1 300 x 300 or larger square logo for the listing) can be made from
`tools/make-icon.py --preview logo.png` (256 px) or by rendering a larger size. Partner Center
uses the package's `StoreLogo` otherwise.

### Submission options: notes for certification

Paste:

```
CrispShot is a free, offline screenshot, annotation and screen-recording tool. It is a classic Win32 desktop app (.NET Framework 4.8, WPF) packaged with the Desktop Bridge.

Why runFullTrust: the app must run as a full-trust desktop process to capture the screen (GDI screen capture of any monitor and window), to register system-wide keyboard shortcuts with RegisterHotKey (for example Ctrl+PrtScn to start a capture from any app), to show its notification-area (tray) icon, and to encode recordings with Media Foundation. It uses no other restricted capability and declares no network capability; the app contains no network code at all.

Startup task: "Start with Windows" uses the manifest's StartupTask (disabled by default), only when the user turns it on.

How to test: no account or sign-in is needed. Start CrispShot from Start; the main window opens. Press Ctrl+PrtScn (or click "Capture region") and drag a rectangle; the capture opens in the editor. Use the tray icon menu for window, full-screen and scrolling capture, screen recording and text grab. Settings open from the tray icon menu.

Privacy: the app collects and transmits nothing. Privacy policy: https://github.com/idabbouseh/crispshot/blob/main/docs/PRIVACY.md
```

Then select **Submit to the Store**. Certification usually takes a few hours to three business
days. Partner Center emails the account owner when it passes or fails, with the reasons.

## 4. After it is live

- The Store installs updates automatically. To ship one: bump `<Version>` in
  `Directory.Build.props`, merge to `main`, download the new `CrispShot-<version>-store` artifact,
  and create a new submission with it (update "What's new" in the listing).
- The portable exe on GitHub Releases continues unchanged for people who cannot use the Store.
- If a user reports that Start with Windows is greyed out, it was turned off in Windows Settings >
  Apps > Startup or by policy; CrispShot shows that line under the switch.

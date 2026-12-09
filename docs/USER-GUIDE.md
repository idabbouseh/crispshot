# CrispShot user guide

This guide explains how to use CrispShot day to day: starting it the first time, taking
screenshots, marking them up, hiding customer data, recording the screen, capturing long pages,
copying text from the screen, changing shortcuts, finding your files, and fixing common problems.
It ends with how to remove CrispShot completely. You do not need to be a developer to follow it.

## Contents

- [First run](#first-run)
- [Capture a region, a window or the full screen](#capture-a-region-a-window-or-the-full-screen)
- [Keys while selecting](#keys-while-selecting)
- [After a capture: the preview](#after-a-capture-the-preview)
- [Annotate a screenshot](#annotate-a-screenshot)
- [Hide customer data safely](#hide-customer-data-safely)
- [Record the screen](#record-the-screen)
- [Capture a long scrolling page](#capture-a-long-scrolling-page)
- [Grab text from the screen](#grab-text-from-the-screen)
- [Pin an image to the screen](#pin-an-image-to-the-screen)
- [Guide Builder: record a how-to guide or test evidence](#guide-builder-record-a-how-to-guide-or-test-evidence)
- [The main window, taskbar and Start menu](#the-main-window-taskbar-and-start-menu)
- [Update CrispShot](#update-crispshot)
- [Change shortcuts](#change-shortcuts)
- [Where files go and how they are named](#where-files-go-and-how-they-are-named)
- [Portable mode](#portable-mode)
- [Troubleshooting](#troubleshooting)
- [Remove CrispShot](#remove-crispshot)

## First run

**1. Start the exe.** CrispShot is one file, `CrispShot.exe`. Put it in a folder you own (for
example `Documents\Tools`) and double-click it. There is no installer and you do not need admin
rights.

**2. If Windows warns you.** The exe is not code-signed, so Windows may show "Windows protected
your PC" (SmartScreen) the first time. Select **More info**, then **Run anyway**. If there is no
such button, right-click the exe, choose **Properties**, tick **Unblock** at the bottom of the
General tab, select **OK**, and start it again. If your company blocks the app completely, ask
your IT team; [SECURITY.md](SECURITY.md) is written for them.

**3. The main window opens.** Large buttons on the left start a capture and show their
shortcuts; your screenshot opens on the right, ready to mark up and copy; your newest captures run
along the bottom. See
[The main window, taskbar and Start menu](#the-main-window-taskbar-and-start-menu). To keep
CrispShot one click away, right-click its taskbar button and choose **Pin to taskbar**.

**4. Find the tray icon.** CrispShot keeps running as an icon in the notification area at the
right end of the taskbar, also after you close the main window. If you cannot see it, select the
small arrow next to the clock to open the hidden icons, then drag the CrispShot icon onto the
taskbar.

- Left-click the icon: capture a region (you can change this in Settings, General, Tray icon
  click; one choice is **Open main window**).
- Right-click the icon: **Open CrispShot** at the top, then every action, grouped as Capture,
  Tools and the app itself (Open captures folder, Settings, Exit). Each entry shows its shortcut,
  if it has one.

**5. The welcome flyout.** The first time CrispShot starts, a small window appears near the tray.
It lists the default shortcuts and has a **Start with Windows** switch. Select **Got it** to close
it, or **Open settings** to look around.

**6. Start with Windows.** Off by default. Turn it on in the welcome flyout or in Settings,
General, if you want CrispShot ready every time you sign in. It adds one entry for your user
account only (see [Remove CrispShot](#remove-crispshot)). When Windows starts it at sign-in,
CrispShot stays in the tray and does not open the main window. If you move the exe to another
folder, turn the switch off and on again so it points to the new place.

Starting the exe again while it runs (double-click, the pinned taskbar icon or the Start menu) does
not open a second copy; it brings up the main window. Starting a newer version replaces the
running one: see [Update CrispShot](#update-crispshot).

## The main window, taskbar and Start menu

Starting `CrispShot.exe` opens the main window. It has three parts:

- **The buttons on the left.** Large buttons for Capture region (the blue one), Capture window,
  Capture full screen, Scrolling capture, Record screen and Grab text, each with its shortcut
  shown as keys, or "No shortcut". Under **More**: Open image, Paste clipboard image, Pin
  clipboard image and Quick capture. At the bottom: **Change shortcuts** (opens Settings on the
  Hotkeys page), **Settings** and **Open captures folder**. A button that takes a capture hides
  the window first, so the window is never in your capture; it comes back when the capture is
  done, or when you cancel it.
- **The screenshot on the right**, with the editing tools above it (see
  [Annotate a screenshot](#annotate-a-screenshot)) and **Copy** at the top right. With nothing
  open, this area tells you the shortcut to press. You can drop an image file here, or press
  Ctrl+V to paste an image from the clipboard.
- **Recent along the bottom.** The screenshots you took or opened since CrispShot started come
  first (the one on screen is outlined), then the newest pictures and recordings in your captures
  folder. Thumbnails show your markup. Click one to open it; recordings carry a small video badge
  and open a panel with **Open**, **Show in folder**, **Copy file** and **Delete**. Right-click a
  thumbnail for **Copy**, **Pin**, **Show in folder** and **Delete** (Delete moves the file to the
  Recycle Bin). When the row is wider than the window, scroll it with the scroll bar under the
  thumbnails or with the mouse wheel over the row (wheel down moves right; Shift+wheel works too).
- **Right-click the screenshot** for **Copy**, **Save as…**, **Pin**, **Show in folder** and
  **Delete**. Delete works as in Recent and then shows the next screenshot. Show in folder is
  unavailable until the screenshot has a file.

Keys in the window: **Enter** copies the screenshot and minimises the window so you can paste it
(turn off Settings, Editor, **Minimise after copy** to keep the window open); **Esc** minimises
the window; **Ctrl+V** opens the image on the clipboard.

The window remembers its size and place. If that place is no longer on a screen (for example a
monitor was unplugged), it opens in the middle of the main screen.

Closing the window does not exit CrispShot: it keeps running in the tray, so your shortcuts keep
working (the first time, a message says so), and your screenshots stay open for the next time you
open the window. To exit, right-click the tray icon, **Exit**.

**Several screenshots.** Each new screenshot opens in the window, and the one you were working on
moves to Recent with its markup still editable: click it to carry on, change or undo what you
drew. While CrispShot runs, up to 12 screenshots (or about 300 MB of them, whichever comes first)
stay editable; older ones become plain pictures with the markup drawn in.

**Your files always match what you see.** When you switch to another screenshot, copy, minimise
the window or exit CrispShot, the screenshot's file is overwritten with the marked-up version.
This applies to an image you opened from elsewhere too. Use **Save as** first if you want to keep
the original file. The unmarked original and your drawings are kept in memory only, never on disk.

**Pin to the taskbar.** While CrispShot runs, right-click its taskbar button and choose **Pin to
taskbar**. The pinned icon starts CrispShot, or opens the main window if it is already running.
Right-click the taskbar button for quick tasks: Capture region, Capture full screen, Record screen
and Grab text.

**Start menu.** Off by default. Turn on Settings, General, **Show in Start menu** (the main window
also offers it once) to add CrispShot to your Start menu, where you can search for it and pin it to
Start. It adds one shortcut for your user account only, and turning the switch off removes it. If
you move the exe, CrispShot updates the shortcut the next time you start it from the new place.

## Update CrispShot

If you installed CrispShot from the Microsoft Store, the Store updates it for you; there is nothing
to do. CrispShot itself never goes online, so it does not check for updates. After an update with
new features, the main window shows a short "What's new" note once. Select **Got it** or the close
button to put it away; it comes back only with the next version's note.

To update the portable version, start the new `CrispShot.exe`. You do not need to exit the old one first: the new
version asks the running one to close, takes its place, and opens its main window. If the old copy
was set to start with Windows or had a Start menu shortcut, those now point to the new exe, so you
can delete the old file.

If the old copy is recording the screen, it keeps running and tells you; stop the recording, then
start the new version again. Versions before 0.3 do not know how to hand over: if one is still
running after two seconds, the new version closes it (only when its file has the same name,
`CrispShot.exe`, and an older version number). Starting the same or an older version just brings
up the running copy's window, as before.

## Capture a region, a window or the full screen

| To capture | Press | What happens |
|---|---|---|
| A region or a window | Ctrl+PrtScn | The screen freezes and dims. Drag a rectangle, or click a highlighted window. |
| A region, quickly | Ctrl+Shift+PrtScn | Quick capture: the same selection, but the main window does not open. The capture is copied and saved, and the preview shows if it is turned on. |
| The active window | Alt+PrtScn | Captures the window you are working in, straight away. |
| The full screen | Shift+PrtScn | Captures the whole monitor the mouse pointer is on, straight away. |

**Region capture.** When the screen freezes, move the mouse: the window under the pointer lights
up with an outline. Click to capture that window, or press and drag to capture any rectangle. A
label above the rectangle shows its size in pixels. The capture is taken when you release the
mouse button. You can drag across several monitors. CrispShot's own pinned images and main
window can be click-selected too, like any other window.

**Active window.** Alt+PrtScn takes the area of the screen where the active window is, exactly as
it looks, including anything lying on top of it. If a CrispShot window is in front, it captures
the topmost window of another app instead.

**Full screen.** Shift+PrtScn captures one monitor: the one the mouse pointer is on. To capture
all monitors at once, use Ctrl+PrtScn and drag across them.

**Delay.** To capture an open menu or a tooltip, set Settings, Capture, **Delay** (0 to 10
seconds). CrispShot then waits that long before it freezes the screen, so you have time to open
the menu.

**Mouse pointer.** Screenshots do not include the pointer unless you turn on Settings, Capture,
**Include the mouse pointer**.

## Keys while selecting

While the screen is frozen, a bar at the bottom of the monitor shows the keys you can press. It
moves to the top when the pointer or the magnifier comes near it.

| Key | What it does |
|---|---|
| Drag | Select a rectangle. |
| Click | Capture the highlighted window (or the whole monitor, if no window is under the pointer). |
| Space (hold while dragging) | Move the whole rectangle instead of resizing it. |
| Arrow keys | Move the pointer by 1 pixel. Hold Shift to move by 10 pixels. |
| Enter | Capture the current rectangle. With nothing selected, capture the monitor under the pointer. |
| Esc | Cancel. |
| Right-click | While dragging: start the selection again. Otherwise: cancel. |
| C | Copy the colour under the pointer as `#RRGGBB` and keep selecting. The magnifier shows **Copied #RRGGBB** for a moment. |
| E | Switch to "capture, then edit". |
| T | Switch to "grab text". |
| R | Switch to "record the screen". |
| S | Switch to "scrolling capture". |
| Tab, Shift+Tab | Cycle through these modes. Pressing the key of the active mode again returns to a plain capture. |

**The magnifier.** Next to the pointer, a zoomed grid of the pixels around it helps you start and
end a selection on exactly the right pixel. Underneath, it shows the pointer's screen position in
pixels (for example **X 1234  Y 567**, counted from the top-left corner of the main monitor) and,
on a second line, a swatch of the pixel's colour with its code (for example **#FFFFFF**). Press C
to copy that code without ending the selection (the hint **C copies colour** reminds you). Turn the magnifier off in Settings, Capture, **Show magnifier**.

**Adjust before capture.** If you prefer to fine-tune the rectangle before it is taken, turn on
Settings, Capture, **Adjust before capture**. The selection then stays on screen with handles: drag
the handles or the middle, use the arrow keys to move it, and press Enter (or double-click inside
it) to capture. The bar then shows Enter as **Confirm**.

**Window detection.** If the window outlines get in your way, turn off Settings, Capture,
**Detect windows**. A click then captures the whole monitor.

## After a capture

By default every screenshot is:

1. copied to the clipboard, so you can paste it straight into Word, PowerPoint, Teams, Outlook or a
   ticket;
2. saved as a PNG file in your captures folder (see
   [Where files go](#where-files-go-and-how-they-are-named));
3. opened in the main window, which comes to the front ready for you to mark it up and copy it.

Settings, Capture, **After a capture** chooses the last step: **Open in CrispShot** (the default)
or **Show a preview**, a small preview at the bottom-right corner of the screen instead of the
window. A finished screen recording follows the same choice. A quick capture (Ctrl+Shift+PrtScn)
never opens the window; it shows the preview when **Show preview** is on.

### The preview

The preview disappears after 5 seconds. Move the mouse over it to keep it open and show its
buttons:

| Button | What it does |
|---|---|
| Copy | Copy the image to the clipboard again. |
| Edit | Open the image in the main window to mark it up. Clicking the picture does the same. |
| Pin | Keep the image on screen as a small always-on-top window. |
| Save as | Save a copy somewhere else, as PNG or JPG. |
| Open folder | Open the captures folder with the file selected. |
| Close | Close the preview. |

You can also drag the picture out of the preview and drop it into Teams, Outlook, a browser upload
box or an Explorer folder; it arrives as a PNG file. Up to three previews stack on top of each
other.

Settings, Capture also has **Copy to clipboard**, **Save to file** and **Show preview** (the preview
when a capture does not open the window). Settings, Preview, **Preview duration** sets how long the
preview stays (1 to 30 seconds).

## Annotate a screenshot

Every capture opens in the main window with the editing tools above it. You can also open a
picture with **Open image** or **Paste clipboard image** (in the main window under **More**, or in
the tray menu), the **Edit** button in the preview, or by dropping an image file onto the window.
The tools work while the screenshot area has the focus (click the picture); they never react while
you type text.

Pick a tool from the toolbar or press its key:

| Tool | Key | Use it for |
|---|---|---|
| Select | V | Select, move and resize what you drew. |
| Arrow | A | Point at something. |
| Line | L | A straight line. |
| Rectangle | R | Frame an area. Outline or filled. |
| Ellipse | O | Circle something. Outline or filled. |
| Text | T | Add a note. Click to place, type, then press Esc or Ctrl+Enter to finish. |
| Step number | N | Numbered markers 1, 2, 3 for step-by-step instructions. Deleting one renumbers the rest. |
| Highlighter | H | Mark text like a highlighter pen; the text underneath stays sharp. |
| Pen | P | Draw freehand. |
| Blur or redact | B | Hide data: pixelate, blur or solid fill (see the next section). |
| Crop | C | Drag the area to keep, then press Enter or select **Apply crop**. Esc cancels. |

The bar under the toolbar changes with the tool: eight colour swatches plus a box for any
`#RRGGBB` colour, thickness S, M, L or XL, text size, outline or fill, and **Shadow**. CrispShot
remembers the last colour and size for each tool. Keys **1** to **8** pick the swatches from left
to right (1 red, 2 orange, 3 yellow, 4 green, 5 blue, 6 purple, 7 black, 8 white); with a shape
selected, they recolour it.

### Start tool and presets

The editor opens on the red arrow. To start on another tool, open Settings, Editor:

- **Start with tool**: the tool the editor is on when it opens, for example Highlighter or
  Rectangle. **The last tool I used** carries on with whatever you picked last (crop is never
  remembered).
- **Start colour**: a swatch or a `#RRGGBB` code for the start tool. Leave it empty (the **×**
  button) to keep the tool's last colour.
- **Start size**: S, M, L or XL, or **The tool's last size**.
- **Shadow** is the same switch as the **Shadow** box in the editor.

The start colour and size apply each time the editor opens; changing them in the editor does not
change the settings.

The three buttons at the end of the tool row are **presets**: a tool with its colour and size.
Click one, or press **Shift+1**, **Shift+2** or **Shift+3**. Set them in Settings, Editor,
**Preset 1** to **Preset 3** (out of the box: red arrow, red rectangle, yellow highlighter). A
preset clears the selection first, so it never recolours a shape you already drew, and it does
nothing while you are cropping.

Everything you draw stays editable. With the Select tool you can move and resize shapes by their
handles. Double-click a text note to change it; while you type, a dashed frame shows the text
box. A thin line around the picture marks the edge of the image; it is not part of the copied or
saved image.

| Shortcut | What it does |
|---|---|
| Ctrl+C | Copy the finished image to the clipboard. |
| Enter | Copy and minimise the window, ready to paste (turn off Settings, Editor, **Minimise after copy** to only copy). |
| Ctrl+S | Save. If the screenshot was already saved as a file, that file is overwritten with the annotated version. Otherwise this works like Save as. |
| Ctrl+Shift+S | Save as a new PNG or JPG file. |
| Ctrl+Z, Ctrl+Y (or Ctrl+Shift+Z) | Undo, redo. There is no limit. |
| Delete or Backspace | Delete the selected shape. |
| Ctrl+D | Duplicate the selected shape. |
| 1 to 8 | Pick a colour swatch (recolours the selected shape). |
| Shift+1, Shift+2, Shift+3 | Switch to preset 1, 2 or 3. |
| Arrow keys | Move the selected shape by 1 pixel; with Shift, by 10. |
| Ctrl+mouse wheel, Ctrl+plus, Ctrl+minus | Zoom. |
| Ctrl+0, Ctrl+1 | Fit to the window, actual size. |
| Mouse wheel, Shift+mouse wheel | Scroll up and down, scroll sideways. |
| Middle-button drag, or Space+drag | Pan. |
| Esc | Minimise the window. Your markup stays; nothing is lost. |

Next to **Copy** are **Save**, **Save as** and **Pin**. The copied and saved image is exactly what
you see, including the crop. You do not need to save by hand: the screenshot's file is updated
with your markup when you switch to another screenshot, copy, minimise or exit.

## Hide customer data safely

Use the **Blur or redact** tool (B) and drag over the data. In the bar, choose how to hide it:

| Style | How safe | Notes |
|---|---|---|
| Solid | Safest. | Paints a solid block (black by default; any colour from the swatches). Nothing of the original can be recovered from the image. Use this for names, numbers, e-mail addresses and anything sensitive. |
| Pixelate | Good with large blocks. | Replaces the area with coarse squares. Choose L or XL for the block size; small blocks on short text (for example a number) can sometimes be guessed. This is the default style. |
| Blur | Weakest. | Looks soft, but short text under a light blur can sometimes be read or reconstructed. Avoid it for real customer data. |

You can make Solid your default in Settings, Editor, **Redaction style**.

### Hide sensitive text in one click

The **Hide sensitive text** button (the struck-through eye in the tool row) reads the text in the
screenshot with the text recognition built into Windows, offline, and covers e-mail addresses,
phone numbers, long numbers (six or more digits that are not a date or a time) and your
**Always hide** words (Settings, Guides) with solid black blocks. The status line says how many it
hid; one **Ctrl+Z** removes them all. Words already under a solid redaction are skipped.

It is a helper, not a guarantee: text recognition can miss small, faint or stylised text, and it
does not know what a customer name looks like. Always look over the image before you share it.
It needs a text recognition language in Windows (see [Grab text](#grab-text-from-the-screen)).

Things to watch:

- **The unredacted original was copied and saved first.** By default the screenshot was copied to
  the clipboard and saved as a file as soon as you took it. After redacting, press **Ctrl+C** (or
  Enter) so the clipboard holds the redacted version. The saved file is overwritten with the
  redacted version when you copy, switch to another screenshot, minimise or exit (or press
  **Ctrl+S** to do it at once); the redaction is then final in the file. If you used Save as,
  delete the original file from the captures folder. An image you opened from another folder is
  different: CrispShot never overwrites it by itself. Press **Ctrl+S** to save your changes into
  it; if you do not, a marked-up copy is saved in the captures folder when you exit, and the
  original stays as it was.
- **Check the whole image** before sharing, including the window title, tabs, the address bar and
  any notifications that were on screen.
- **Previews and pins** made before you redacted still show the original.
- If your Windows clipboard history (Win+V) is turned on, earlier clipboard entries stay there
  until you clear them. That is a Windows feature and CrispShot does not control it.

## Record the screen

1. Right-click the tray icon and choose **Record screen**, or press Ctrl+PrtScn and then R.
2. Select the area to record, as for a screenshot.
3. A thin border appears around the area and a small control bar next to it, showing the time.
   Neither appears in the recording.
4. Use the bar to **Pause** and resume, **Stop and save**, or **Discard**. You can also stop by
   clicking the tray icon (it shows a red dot while recording), with the Record screen shortcut if
   you assigned one, or from the tray menu: while recording, its entry reads **Stop recording**
   with the elapsed time, and during the countdown **Cancel recording**.

When it is done, a preview offers **Open**, **Open folder**, **Copy file** (paste it into a chat,
an e-mail or a folder) and **Delete** (moves the file to the Recycle Bin).

Settings, Recording:

| Setting | Default | Notes |
|---|---|---|
| Format | MP4 | MP4 is small and smooth. GIF plays anywhere but files are larger. |
| MP4 frame rate | 30 fps | 10 to 60. |
| GIF frame rate | 15 fps | 5 to 30. |
| Record the mouse pointer | On | |
| Countdown | 0 s | Up to 10 seconds before recording starts. |
| Quality | Normal | Low, Normal or High (MP4). |
| Maximum length | 30 min | Recording stops and saves by itself after this time (1 to 120 minutes). |

Recordings are video only, without sound. Recording also stops and saves by itself when the disk
has less than 200 MB free. Very large areas are scaled down (MP4 above 4096 × 2304 pixels, GIF
above about 1920 × 1080 pixels in total), and a message says so. The area must be at least 8 × 8 pixels.

Recordings are always saved to the captures folder, even when **Save to file** is off for
screenshots, and are named `Recording` plus the date and time.

## Capture a long scrolling page

Use this for a web page, a document or a list that is longer than the screen.

1. Right-click the tray icon and choose **Scrolling capture**, or press Ctrl+PrtScn and then S.
2. Select the part of the window that scrolls (click a window to take all of it). Leave out fixed
   bars if you can.
3. CrispShot moves the mouse pointer to the middle of the area and scrolls down step by step,
   taking a picture each time. The first step uses Settings, Scrolling capture, **Wheel notches to
   start with** (default 3); later steps adjust themselves and grow towards about half the height
   of the area, and get smaller again if the pictures become hard to match. A small panel shows progress. Do not touch the mouse or keyboard
   while it runs.
4. It stops by itself at the end of the page. Press **Esc** or select **Stop** to stop earlier; you
   keep what was captured so far.

The result is one tall image that goes through the normal after-capture steps (clipboard, file,
preview). With the mouse wheel method, the pointer is put back where it was.

Limits:

- It scrolls down only.
- It is best effort. Pages that load more content as you scroll, animate, play video, or change
  while scrolling can stitch imperfectly. Sticky headers and footers are usually kept once.
- It stops at Settings, Scrolling capture, **Maximum height** (default 30,000 pixels) or
  **Maximum frames** (default 200). You can raise both.
- If a step seems to do nothing, CrispShot tries once more with a slightly bigger step before it
  decides it has reached the end.
- If the page does not move at all, set **Scroll with** to **Page down** (or **Down arrow**) and
  try again. Those send key presses to the window that was active instead of the mouse wheel.
  Page down always moves one page per step; Down arrow adjusts its step like the mouse wheel.
- If the first scroll jumps too far, lower **Wheel notches to start with**.
- Windows that run as administrator ignore scrolling from normal apps, so they cannot be captured
  this way.
- The selected area must be at least 16 pixels wide and 64 pixels tall.

## Grab text from the screen

1. Right-click the tray icon and choose **Grab text**, or press Ctrl+PrtScn and then T.
2. Select the area with the text.
3. The text is copied to the clipboard and shown in a small window next to the selection, where
   you can correct it and select **Copy** again.

This uses the text recognition built into Windows; nothing is sent anywhere. It works with the
languages installed in Windows. When more than one is installed, a language list appears in the
result window; the language you pick there is remembered (there is no language setting in the
Settings window). Settings, Text has **Copy text automatically** and **Enlarge small text** (both
on), which helps with small fonts.

## Pin an image to the screen

A pinned image floats above all windows, which is handy for comparing or copying values. Pin from
the preview (**Pin**), from the main window (**Pin** next to Copy), or with **Pin clipboard image** in the tray
menu.

| Do this | To |
|---|---|
| Drag | Move it. |
| Mouse wheel | Zoom (10% to 800%). |
| Ctrl+C | Copy it. |
| Ctrl+S | Save it as a file. |
| Ctrl+0 | Back to actual size. |
| Right-click | Menu: Copy, Save as, Edit, Actual size, Close. |
| Double-click or Esc | Close it. |

## Guide Builder: record a how-to guide or test evidence

The Guide Builder records a task step by step and turns it into a document you can edit and
share: a how-to guide, or a test-evidence pack with expected and actual results. Everything
happens on your PC; nothing is uploaded.

### Record

1. Choose **New guide** in the main window (or in the tray menu). A small panel asks for a title
   (optional), the mode (**How-to** or **Test evidence**), what each step captures (the active
   window, the full screen of the monitor under the pointer, or a region you choose once), and
   whether to **Capture a step on every mouse click**. That switch is off by default and off again
   for every new guide. While it is on, CrispShot sees mouse clicks, never typing.
2. Choose **Start**. The main window hides and a small dark bar shows the step count with **Add
   step**, **Add note**, **Undo last**, **Pause** and **Finish**.
3. Do the task. Press **Ctrl+Alt+PrtScn** (or **Add step**) for each step, or just click if click
   capture is on. Each step gets a click marker where the pointer was and a title written for you,
   such as "Click **Save**." Any normal capture you take meanwhile also becomes a step.
   **Ctrl+Alt+PrtScn** with no guide running starts one with your default settings.
4. Choose **Finish**. The guide opens in the main window.

### Edit

The Guide view replaces the screenshot editor while a guide is open:

- **Header:** the guide's title, the **How-to / Test evidence** switch, **Undo** and **Redo**,
  **Check for sensitive data**, **Save**, **Export**, and **Close guide**. A line tells you whether
  the guide is saved and whether it has been checked since the last change.
- **Steps on the left:** numbered, with a small picture. Drag a step to move it, or select it and
  press **Alt+Up** / **Alt+Down**. **Delete** removes it. Right-click for **Insert note above**,
  **Insert note below** and **Delete**. A note is a step with text only; it is not numbered.
- **The selected step on the right:** its title (words between `**` show in bold; select words
  and press **Ctrl+B**), an optional description, and its screenshot in the same editor as any
  capture, with every tool. The click marker is a normal annotation: move it or delete it.
- **Undo:** Ctrl+Z in the step list or the header undoes guide changes (titles, order, notes,
  evidence fields). In the screenshot, Ctrl+Z undoes markup.
- **Test evidence:** each step gets **Expected result**, **Actual result**, **Status** (Not run,
  Pass, Fail, Blocked) and **Comment**, and the guide gets **Tester**, **Environment** and **Test
  case**. Exports then start with a summary table of every step's status.

To look at another screenshot while a guide is open, use any capture button or the Recent row;
the guide stays open and is first in the Recent row, so one click brings it back.

### Check for sensitive data

**Check for sensitive data** reads the text in every step's screenshot (with the text
recognition built into Windows, on your PC) and lists what it finds: email addresses, phone
numbers, long numbers (6 or more digits, not dates or times) and the words you always hide. Each
match has a small picture and a check box. **Hide selected** covers every selected match in every
step with a solid box and, if you leave the option on, replaces the same text in the step titles
and descriptions with `[hidden]`.

Detection is best effort: it can miss text (small, rotated or low-contrast text, text in
pictures) and flag things that are fine. Always look through the steps yourself before you share.

The words you always hide: add words for this guide in the panel, one per line, or for every
guide in **Settings, Guides, Always hide** (for example a customer name or project code).

### Export

**Export** offers **Word document**, **PowerPoint**, **Web page** (one file with the pictures
inside), **Markdown** (a folder with `guide.md` and an `images` folder) and **Copy for Word or
Outlook** (paste the guide into a document or an email). Every picture is exported flattened, so
hidden areas cannot be uncovered in the output. Word pages are A4, or Letter where your region uses
it. If the guide changed since the last check for sensitive data, Export asks whether to check
first. With **Open the file after export** on (Settings, Guides), the file opens when it is ready.

### Save, open and recover

**Save** (Ctrl+S) writes a `.crispguide` file, by default in the `Guides` folder of your captures
folder. When you save, hidden areas are burned into the screenshots for good and the hiding boxes
are removed; all other markup stays editable. Open a guide again with **Open guide** in the main
window, by dropping the file on the window, or with `CrispShot.exe edit <file>`.

While a guide is open, CrispShot keeps a working copy in `%LOCALAPPDATA%\CrispShot\guides`
(hidden areas burned in, like a saved guide). If CrispShot or Windows stops before you close the
guide, the main window offers to **Recover** it next time. **Close guide** asks to save unsaved
changes and removes the working copy.

### Settings

**Settings, Guides:** what each step captures by default, whether steps get a click marker, the
default mode, the tester name for test evidence, the words you always hide, and whether to open
the file after export.

## Change shortcuts

Select **Change shortcuts** in the main window, or open Settings (right-click the tray icon,
**Settings**) and go to **Hotkeys**. Every action is
listed, including the ones without a default shortcut (Scrolling capture, Record screen, Grab text,
Pin clipboard image, Paste clipboard image, Open image, Open CrispShot, Open captures folder,
Settings).

- Click a shortcut box and press the new keys. Most keys need Ctrl, Alt or Win as well; PrtScn,
  Pause, Scroll Lock and F1 to F24 can be used alone.
- Press Backspace or Delete in the box to remove a shortcut. Esc cancels.
- The label next to each box shows **Active**, **In use by another app**, **Not a valid shortcut**
  or **Not set**.
- **Reset to defaults** on the Hotkeys page restores the default shortcuts (and removes the ones
  you added).

Shortcuts work in every app. They use the standard Windows mechanism for global shortcuts, so a
shortcut that another app has already taken cannot be used by CrispShot at the same time.

## Where files go and how they are named

| What | Where |
|---|---|
| Screenshots and recordings | `Pictures\CrispShot\<year>-<month>`, for example `Pictures\CrispShot\2026-12` |
| Settings | `%APPDATA%\CrispShot\settings.json` (or next to the exe in [portable mode](#portable-mode)) |
| Log files | `%LOCALAPPDATA%\CrispShot\logs` |
| Temporary files | `%LOCALAPPDATA%\CrispShot\temp` (cleaned up automatically after a day) |

If your Pictures folder is redirected (for example to OneDrive), CrispShot follows it, so captures
are synced wherever your Pictures folder is synced. Choose another folder in Settings, Capture,
**Captures folder** if that is not what you want. Leave it empty to use the default. Turn off
**Monthly subfolders** to put everything in one folder.

Screenshots are named `Screenshot 2026-12-01 143005.png` by default (date, then time as hours,
minutes and seconds). Change the pattern in Settings, Capture, **File name**, using these tokens:

| Token | Becomes |
|---|---|
| `{yyyy}` `{yy}` `{MM}` `{dd}` | Year, two-digit year, month, day |
| `{HH}` `{hh}` `{mm}` `{ss}` `{fff}` `{tt}` | Hour (24 h), hour (12 h), minute, second, milliseconds, AM/PM |
| `{w}` `{h}` | Width and height in pixels |
| `{n}` | A counter: the first free number |
| `{title}` | The window title |
| `{process}` | The app name, for example `chrome` |

`{title}` is not in the default name on purpose: window titles often contain customer or project
names. If a name is already taken, CrispShot adds " (2)", " (3)" and so on. Choose PNG or JPG in
**File format**, and the JPG quality (default 90%).

Recordings use the same folder and monthly subfolders, but are always named
`Recording 2026-12-01 143005.mp4` (or `.gif`).

Settings, About shows the exact settings file in use with a **Show file** button, and has an
**Open log folder** button.

## Portable mode

To keep the settings with the exe (for example on a USB stick, or to hand a teammate a
pre-configured folder), put a file named `settings.json` in the same folder as `CrispShot.exe`. If
you are starting fresh, the file can contain just `{}`. CrispShot then reads and saves its settings
there instead of in `%APPDATA%`. Settings, About then labels the settings file "Settings file (portable mode)".

In portable mode a relative captures folder, such as `Captures`, is taken relative to the exe's
folder. Log and temporary files still go to `%LOCALAPPDATA%\CrispShot`.

## Troubleshooting

**A shortcut does nothing, or Settings shows "In use by another app".** Another program has taken
that key combination (some laptop utilities and other screenshot tools do this). Close that
program and select **Try again** on the Hotkeys page, or choose different keys. Windows gives a
global shortcut to whichever app asks first.

**Start with Windows switches itself off again.** If Windows refuses the change to the startup
entry, CrispShot shows "Could not turn on Start with Windows", puts the switch back to the real
state and writes the details to the log.

**Bare PrtScn opens Snipping Tool.** That is a Windows setting. If you assign PrtScn alone to a
CrispShot action and it does not work, turn off "Use the Print screen key to open screen capture"
in Windows Settings, Accessibility, Keyboard (the Hotkeys page has an **Open keyboard settings**
button), then select **Try again**. CrispShot does not change Windows settings for you, and the
default shortcuts (Ctrl+PrtScn and so on) do not need this change.

**Black or missing areas in a capture.** Some apps protect their windows from screen capture, for
example video players with copy protection and some secure or banking apps. They appear black or
empty in CrispShot, just as in other capture tools. CrispShot does not try to get around this.

**Colours look washed out.** On a screen with HDR turned on, captures can look pale. Turn HDR off
in Windows Settings, System, Display while you take the screenshot.

**Text grab says no language is installed.** Add a language in Windows Settings, Time & language,
Language & region; its optional features include text recognition (OCR). On a managed laptop this
may need your IT team.

**A recording was saved as GIF instead of MP4.** MP4 uses the video encoder that comes with
Windows (Media Foundation). Some Windows editions do not include it (for example "N" editions
without the Media Feature Pack). CrispShot then records a GIF and says why in a message. If an area is too large for the encoder, it first tries a smaller size.

**Scrolling capture does not scroll or stops early.** See the limits in
[Capture a long scrolling page](#capture-a-long-scrolling-page). The message after the capture
says why it stopped.

**Nothing happens when I start the exe.** CrispShot may already be running; look for its icon in
the hidden icons next to the clock.

**Something else went wrong.** Errors appear as a short message at the bottom-right of the screen
and are written to the log (Settings, About, **Open log folder**). The log contains sizes, file
paths and error details, not window titles, clipboard text or image content.

## Remove CrispShot

1. Turn off Start with Windows: Settings, General, **Start with Windows**. Do this before deleting
   the exe, or an entry pointing to the missing file stays behind.
2. Turn off **Show in Start menu** in the same place, which removes the Start menu shortcut. If you
   pinned CrispShot to the taskbar or to Start, right-click it and choose **Unpin**.
3. Exit CrispShot: right-click the tray icon, **Exit**.
4. Delete `CrispShot.exe` (and `settings.json` next to it, if you used portable mode).
5. Delete the settings folder: `%APPDATA%\CrispShot`.
6. Delete the log and temporary files folder: `%LOCALAPPDATA%\CrispShot`.
7. Keep or delete your captures in `Pictures\CrispShot` (or the folder you chose).

To open those folders, paste the path (for example `%APPDATA%\CrispShot`) into the Explorer address
bar. If you forgot step 1 and the exe is gone, the leftover entry is the value named `CrispShot`
under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`; you can also turn it off in
Task Manager, Startup apps. If you forgot step 2, delete `CrispShot.lnk` from
`%APPDATA%\Microsoft\Windows\Start Menu\Programs`.

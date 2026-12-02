# Guide Builder: design spec (version 0.4.0)

The one major enhancement after 0.3.0. It turns CrispShot from a screenshot tool into a
documentation tool: record a task step by step and get a finished, editable how-to document or
test-evidence pack, fully offline.

Why this one: Windows' Steps Recorder is deprecated with no replacement; Scribe and Tango do this
in the cloud for a per-user monthly fee, with export and redaction behind paid plans; Snagit's Step
Capture and Smart Redact are paid; no free capture tool does it. Our edge is offline, free, one
exe, with redaction and test evidence built in.

Owner decisions (do not reopen): both capture methods, shortcut by default and automatic click
capture as an opt-in; extras in this build are auto-written step text, guide-wide redaction and
test evidence mode; a branded template is NOT in this build.

## 1. Concept

A guide is an ordered list of steps. A step has a screenshot with annotations (including a click
marker), a one-sentence title, an optional description, a timestamp, and optional evidence fields.
A guide has a title and a mode: How-to or Test evidence.

## 2. User flows

1. **Start.** A large sidebar button "New guide" (and action `guide.start`). A small start panel
   asks: title (optional); mode; what each step captures (active window, the default; full screen
   of the monitor under the pointer; or a region chosen once); and a switch "Capture a step on
   every mouse click", off by default, with the sentence "While this guide is being recorded,
   CrispShot sees mouse clicks. It never sees typing." The main window then hides and the HUD shows.
2. **Record.** A dark, opaque HUD bar (same look as the recording bar; draggable; excluded from
   capture): "Guide · 3 steps", Add step (shows its shortcut), Add note, Undo last, Pause, Finish.
   - Shortcut capture: action `guide.step`, default Ctrl+Alt+PrtScn. With no session running it
     starts one with the default settings and adds the first step.
   - Automatic capture (opt-in): a left or right button press anywhere outside CrispShot's own
     windows captures at once, before the target app reacts. A double-click is one step. At most
     about four steps a second. The wheel is ignored.
   - Any normal capture taken during a session (region, window, scrolling) becomes a step instead
     of opening the app.
   - Each step gets a click marker at the pointer position when the pointer is inside the captured
     area, and an auto-written title (section 4).
3. **Finish.** The main window opens in the Guide view.
4. **Edit.** Left: numbered step thumbnails; drag to reorder; context menu Delete, Insert note
   above/below. Right: title box, description box, and the step's image in the existing embedded
   editor with every annotation tool. The click marker is a normal annotation (new kind): movable,
   deletable. In Test evidence mode a panel adds Expected result, Actual result, Status (Not run,
   Pass, Fail, Blocked) and Comment per step, and Tester, Environment and Test case at guide level.
5. **Check for sensitive data.** Runs offline OCR over every step in the background and lists
   matches by kind with a small preview and a check box each: emails, phone numbers, long numbers
   (6 or more digits, not dates or times), and the always-hide list (guide-level terms plus a
   global list in settings). "Hide selected" adds solid redactions on every match in every step
   and can also replace the same text in titles and descriptions. Export warns when the check has
   not been run since the last change. The panel says plainly that detection is best effort and
   the user must review before sharing.
6. **Export.** Word (.docx), PowerPoint (.pptx), Web page (single .html), Markdown (.md plus an
   images folder), and "Copy for Word or Outlook" (RTF on the clipboard). Every export uses
   flattened images, so redactions are final in the output. Evidence mode adds a summary table
   (step, title, status, time) and the per-step fields.
7. **Save and open.** A `.crispguide` file: a zip with `guide.json`, `steps/NNN.png` and
   `steps/NNN.annotations.json`. On save, redaction annotations are burned into the step image and
   removed from the annotation list, so a saved guide never contains the hidden pixels; other
   annotations stay editable. Default folder: `<captures folder>\Guides`. While a guide is open it
   autosaves to `%LOCALAPPDATA%\CrispShot\guides\` for crash recovery; that working copy is removed
   when the guide is closed.

Memory: keep step images as PNG bytes or files and decode only the selected step, so a 50-step
guide stays small.

## 3. Core contracts (`src/CrispShot/Core/Guides`, platform-neutral, unit-tested)

```csharp
enum GuideMode { HowTo, TestEvidence }
enum StepStatus { NotRun, Pass, Fail, Blocked }
enum ClickAction { None, Click, RightClick, DoubleClick }
enum TargetKind { Unknown, Button, Link, Field, CheckBox, RadioButton, List, ListItem, MenuItem, Tab, TreeItem, Text }

sealed class ClickTarget { ClickAction Action; TargetKind Kind; string Name; string WindowTitle; string AppName; }
sealed class GuideStep  { string Id; string Title; string Description; DateTime Time;
                          bool IsNote;                         // a text-only step with no image
                          int ImageWidth, ImageHeight; PointI? Click;   // image pixels
                          string Expected, Actual, Comment; StepStatus Status; }
sealed class Guide      { string Title; GuideMode Mode; DateTime Created;
                          string Tester, Environment, TestCase;
                          List<string> AlwaysHide; List<GuideStep> Steps; }

static class StepText      { string Describe(ClickTarget target, int stepNumber); }   // section 4
static class SensitiveText { IReadOnlyList<SensitiveMatch> Find(IReadOnlyList<OcrWordBox> words, IEnumerable<string> alwaysHide); }
sealed class SensitiveMatch { SensitiveKind Kind /*Email, Phone, LongNumber, Term*/; string Text; IReadOnlyList<RectI> Boxes; }
static class GuidePackage  { void Save(Stream zip, Guide guide, IStepContent content); Guide Load(Stream zip, out IStepContent content); }
interface IStepContent     { byte[] GetPng(string stepId); string GetAnnotationsJson(string stepId); }
interface IGuideExporter   { void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options); }
        // DocxExporter, PptxExporter, HtmlExporter, RtfExporter; MarkdownExporter writes to a folder
interface IStepImages      { byte[] GetFlattenedPng(string stepId); }
```

Reuse what exists: `Core/Annotations` (add the ClickMarker kind there), `Core/Json`, `Core/Ocr`.
Zip through in-box `System.IO.Compression` (add the framework reference; it adds no DLL).

## 4. Step text (pure function, unit-tested)

| Kind | Title |
|---|---|
| Button | Click **Name**. |
| Link | Click the **Name** link. |
| Field | Click the **Name** field. |
| CheckBox | Select the **Name** check box. |
| RadioButton, ListItem, TreeItem | Select **Name**. |
| List | Open the **Name** list. |
| MenuItem | Choose **Name**. |
| Tab | Go to the **Name** tab. |
| no usable name | Click the marked spot. |
| shortcut capture without a click | Step N |

Right-click and double-click replace the verb ("Right-click", "Double-click"). Clean the name:
trim, collapse white space, drop a trailing colon, cap at 80 characters. Bold is stored as
`**...**` and rendered as bold by the UI and every exporter.

Where the name comes from (Windows side): UI Automation `AutomationElement.FromPoint` (in-box
`UIAutomationClient` and `UIAutomationTypes`), run off the UI thread with a 400 ms timeout, walking
up to the nearest named control. If that gives nothing, OCR a small area around the click and take
the nearest word or line. Never log names or titles.

## 5. Exporters (pure, deterministic, unit-tested)

- **DOCX:** a minimal WordprocessingML package written by hand: content types, package rels,
  `word/document.xml` with its rels, `word/styles.xml`, media, core properties. No numbering part:
  step numbers are text. Page size A4 or Letter passed in as an option (the app chooses from the
  region). Images scaled to the text width, aspect kept, EMU arithmetic exact.
- **PPTX:** 16:9; a title slide, then one slide per step with the title, the picture fitted in the
  remaining area, and the description if any. PowerPoint insists on a slide master, a layout and
  a theme: include the minimal valid set.
- **HTML:** one self-contained file, inline CSS, base64 images, prints well.
- **Markdown:** `guide.md` plus `images/step-NN.png`.
- **RTF:** for the clipboard, pictures embedded as `\pngblip`.

Blind-build risk: Word and PowerPoint reject files that are slightly wrong. Model the packages on
files produced by `python-docx` and `python-pptx` (install them locally to study and to validate),
and add `tools/validate-office-exports.py`, which opens every exported sample with those libraries
and checks paragraph, image and slide counts. CI installs pinned versions and runs it against the
samples the self-test writes.

## 6. Capture during a session (Windows)

- A session is a small state machine: Idle, Running, Paused, Finished.
- Automatic click capture uses Raw Input: `RegisterRawInputDevices` for the mouse only (usage page
  1, usage 2) with `RIDEV_INPUTSINK`, registered when a session with the switch on starts and
  removed when it pauses or finishes. Only button-down flags are read; movement is ignored; the
  keyboard is never registered. Keep it in one small file so a reviewer can read all of it.
- On a click: capture first (synchronously), then resolve the step text asynchronously.
- Clicks on CrispShot's own windows are ignored.

## 7. Settings (new section "Guides")

Default step scope; click marker on or off; default mode; tester name; always-hide list (needs a
multi-line text kind in the settings UI); open the file after export. The automatic-capture switch
is chosen per guide in the start panel and defaults to off every time.

## 8. Rules and documentation

- PLAN section 1 rule 3 changes to: no keyboard or mouse hooks; global hotkeys through
  `RegisterHotKey`; and, only while a guide is being recorded with automatic capture switched on,
  mouse button events through Raw Input, never keyboard input. The guard tests must enforce what
  they can: still no `SetWindowsHookEx`, and the raw-input registration is unit-tested to request
  the mouse only.
- SECURITY.md: Raw Input (what, when, why), UI Automation (reads the name and type of the control
  under the pointer when a step is captured), OCR over step images, what a `.crispguide` file and
  the autosave folder contain, that exports are local files.
- USER-GUIDE.md gets a Guide Builder chapter; QUICK-START.txt one line; README the feature.

## 9. Work packages (sequential, one branch `feature/guide-builder`)

| Package | Scope | Windows runs |
|---|---|---|
| G1 Core | Section 3 to 5: model, package, step text, sensitive-text matcher, exporters, ClickMarker in the annotation model, unit tests, the validation script | none |
| G2 Capture | Section 6 and flows 1 to 3: session, shortcut and automatic capture, UI Automation and OCR step text, HUD, start panel, click-marker rendering, self-tests | up to 2 |
| G3 Workspace | Flows 4 to 7, section 7 and 8: Guide view, evidence panel, sensitive-data check, export and save/open UI, settings, docs, version 0.4.0, CI step for the validation script, self-tests | up to 3 |

Self-tests must include an end-to-end one: a test window with named controls, a real synthetic
click, and a check that one step appears with the right title, image and marker.

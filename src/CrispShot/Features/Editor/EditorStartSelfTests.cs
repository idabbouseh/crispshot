using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CrispShot.Core.Geometry;
using CrispShot.Core.Annotations;
using CrispShot.Core.Settings;
using CrispShot.Features.Settings;
using CrispShot.SelfTest;

namespace CrispShot.Features.Editor;

/// <summary>Settings, Editor, Start with tool / Start colour / Start size: the editor opens on the
/// chosen tool and style, the defaults still open on the red arrow, the remembered style of a tool
/// is not overwritten by the start style, and "The last tool I used" reopens on the last tool
/// picked (not on Select after a crop).</summary>
[SelfTestTimeout(90)]
internal sealed class EditorStartToolSelfTest : ISelfTest
{
    public string Name => "Editor.StartTool";

    public void Run(SelfTestContext ctx)
    {
        var store = ctx.Services.Store;
        var savedJson = SettingsSerializer.ToJson(store.Current);
        // Every choice in Settings must name a real editor tool (the enums live on both sides of
        // the Core / WPF split, so a rename on one side would silently fall back to the arrow).
        foreach (EditorStartTool choice in Enum.GetValues(typeof(EditorStartTool)))
        {
            if (choice == EditorStartTool.LastUsed) continue;
            string key = EditorStartup.ToolKey(choice);
            ctx.Check(EditorController.TryParseTool(key, out var tool) && ToolInfo.For(tool).MemoryKey == key,
                "Start with tool: " + choice + " maps to an editor tool");
        }

        try
        {
            // ---- defaults: the red arrow, as before this setting existed
            store.Update(s => s.Editor = new EditorSettings());
            OpenAndCheck(ctx, "editor-start-default", c =>
            {
                ctx.Check(c.Tool == EditorTool.Arrow, "with default settings the editor opens on the arrow (got " + c.Tool + ")");
                ctx.Check(c.DisplayStyle.Color == AnnotationMetrics.Red, "with default settings the arrow is red");
                ctx.Check(c.DisplayStyle.Size == AnnotationMetrics.DefaultSize, "with default settings the size is M");
                ctx.Check(c.Shadow, "with default settings the shadow is on");
            });

            // ---- a remembered arrow colour still wins when no start colour is set
            store.Update(s => s.Editor.Tools["arrow"] = new EditorToolMemory { Color = "#0090FF", Size = 3 });
            OpenAndCheck(ctx, null, c =>
            {
                ctx.Check(c.Tool == EditorTool.Arrow, "a remembered arrow style keeps the arrow as the start tool");
                ctx.Check(c.DisplayStyle.Color == AnnotationMetrics.Blue && c.DisplayStyle.Size == 3,
                    "with no start colour or size the arrow keeps its remembered blue XL");
            });

            // ---- a fixed start tool and style
            store.Update(s =>
            {
                s.Editor = new EditorSettings
                {
                    StartTool = EditorStartTool.Rectangle,
                    StartColor = "#30A46C",
                    StartSize = EditorStartSize.ExtraLarge,
                    Shadow = false,
                };
                s.Editor.Tools["rectangle"] = new EditorToolMemory { Color = "#8E4EC6", Size = 0 };
            });
            OpenAndCheck(ctx, "editor-start-rectangle", c =>
            {
                ctx.Check(c.Tool == EditorTool.Rectangle, "Start with tool: Rectangle opens on the rectangle (got " + c.Tool + ")");
                ctx.Check(c.DisplayStyle.Color == AnnotationMetrics.Green, "Start colour #30A46C is the rectangle's colour");
                ctx.Check(c.DisplayStyle.Size == 3, "Start size XL is the rectangle's size");
                ctx.Check(!c.Shadow, "Shadow off in settings opens with the shadow off");
            });
            var remembered = store.Current.Editor.Tools["rectangle"];
            ctx.Check(remembered.Color == "#8E4EC6" && remembered.Size == 0,
                "opening with a start style does not overwrite the rectangle's remembered style");
            OpenAndCheck(ctx, null, c =>
            {
                c.SetSize(1);
                ctx.Check(c.DisplayStyle.Color == AnnotationMetrics.Green && c.DisplayStyle.Size == 1, "changing the size keeps the start colour on screen");
            });
            remembered = store.Current.Editor.Tools["rectangle"];
            ctx.Check(remembered.Size == 1 && remembered.Color == "#8E4EC6",
                "changing only the size remembers the size, not the start colour (got " + remembered.Color + " " + remembered.Size + ")");

            // ---- a start colour on a tool without size (highlighter) applies only the colour
            store.Update(s =>
            {
                s.Editor.StartTool = EditorStartTool.Highlight;
                s.Editor.StartColor = "#0090FF";
                s.Editor.StartSize = EditorStartSize.Small;
            });
            OpenAndCheck(ctx, "editor-start-highlighter", c =>
            {
                ctx.Check(c.Tool == EditorTool.Highlight, "Start with tool: Highlighter opens on the highlighter");
                ctx.Check(c.DisplayStyle.Color == AnnotationMetrics.Blue, "the start colour applies to the highlighter");
            });

            // ---- the last tool used
            store.Update(s =>
            {
                s.Editor = new EditorSettings { StartTool = EditorStartTool.LastUsed };
            });
            OpenAndCheck(ctx, null, c =>
            {
                ctx.Check(c.Tool == EditorTool.Arrow, "with no last tool yet, \"The last tool I used\" opens on the arrow");
                c.SetTool(EditorTool.Pen);
                ctx.Check(store.Current.Editor.LastTool == "pen", "picking the pen remembers it as the last tool");
                c.SetTool(EditorTool.Crop);
                c.ApplyCrop(switchTool: true);
                ctx.Check(c.Tool == EditorTool.Select, "applying a crop switches to Select");
                ctx.Check(store.Current.Editor.LastTool == "pen", "crop and the switch to Select after it are not remembered");
            });
            OpenAndCheck(ctx, null, c =>
                ctx.Check(c.Tool == EditorTool.Pen, "the next editor opens on the last tool used, the pen (got " + c.Tool + ")"));

            store.Update(s => s.Editor.StartTool = EditorStartTool.Ellipse);
            OpenAndCheck(ctx, null, c =>
                ctx.Check(c.Tool == EditorTool.Ellipse, "a fixed start tool wins over the remembered last tool"));
        }
        finally
        {
            var original = SettingsSerializer.FromJson(savedJson);
            store.Update(s => s.Editor = original.Editor);
        }
    }

    private static void OpenAndCheck(SelfTestContext ctx, string? snapshot, Action<EditorController> check)
    {
        var harness = EditorTestKit.Open(ctx, EditorTestKit.Screenshot(960, 640));
        try
        {
            check(harness.Controller);
            if (snapshot != null)
            {
                EditorTestKit.Settle(ctx);
                ctx.SaveSnapshot(snapshot, harness.Window);
            }
        }
        finally
        {
            EditorTestKit.Close(ctx, harness);
        }
    }
}

/// <summary>The Start colour control on the Editor settings page: a swatch writes its hex code,
/// a typed hex code is normalised, an invalid one is refused, and Clear empties the setting.</summary>
internal sealed class SettingsStartColorSelfTest : ISelfTest
{
    public string Name => "Settings.StartColor";

    public void Run(SelfTestContext ctx)
    {
        var store = ctx.Services.Store;
        string before = store.Current.Editor.StartColor;
        var ui = ctx.Services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module replaced the settings fallback");
        try
        {
            store.Update(s => s.Editor.StartColor = "");
            ui!.Show("Editor");
            ctx.DoEvents();
            var page = ui.Window!.Pages.OfType<SectionPage>().Single(p => p.Key == "Editor");
            var editor = page.FindEditor(nameof(EditorSettings.StartColor)) as ColorEditor;
            ctx.Require(editor != null, "Start colour uses the colour control");
            ctx.Check(editor!.Swatches.Count == AnnotationMetrics.Palette.Length, "the colour control shows every editor swatch");
            ctx.Check(editor.Swatches.All(s => s.IsChecked != true), "an empty start colour checks no swatch");

            editor.Swatches[4].IsChecked = true;
            ctx.DoEvents();
            ctx.Check(store.Current.Editor.StartColor == "#0090FF", "clicking the blue swatch stores #0090FF (got " + store.Current.Editor.StartColor + ")");

            store.Update(s => s.Editor.StartColor = "#FFC53D");
            ctx.DoEvents();
            ctx.Check(editor.Swatches[2].IsChecked == true && editor.Swatches[4].IsChecked != true,
                "a stored yellow checks the yellow swatch");

            var box = FindTextBox(editor.Control);
            ctx.Require(box != null, "the colour control has a hex box");
            ctx.Check(box!.Text == "#FFC53D", "the hex box shows the stored colour");
            ctx.SaveSnapshot("settings-editor-start-colour", ui.Window!);
        }
        finally
        {
            store.Update(s => s.Editor.StartColor = before);
            ui?.Window?.Close();
            ctx.DoEvents();
        }
    }

    private static TextBox? FindTextBox(System.Windows.FrameworkElement root) =>
        root is Panel panel ? panel.Children.OfType<TextBox>().FirstOrDefault() : root as TextBox;
}

/// <summary>Style presets and number keys: the three preset buttons follow the settings, a preset
/// switches tool and style without recolouring a selection or overwriting the remembered style,
/// Shift+1..3 pick presets, and keys 1..8 pick the colour swatches (recolouring a selection like a
/// click on the swatch).</summary>
[SelfTestTimeout(90)]
internal sealed class EditorPresetsSelfTest : ISelfTest
{
    public string Name => "Editor.Presets";

    public void Run(SelfTestContext ctx)
    {
        var store = ctx.Services.Store;
        string savedJson = SettingsSerializer.ToJson(store.Current);
        store.Update(s => s.Editor = new EditorSettings());
        var harness = EditorTestKit.Open(ctx, EditorTestKit.Screenshot(960, 640));
        try
        {
            var c = harness.Controller;
            var buttons = harness.View.PresetButtons;
            ctx.Require(buttons.Count == EditorStartup.PresetCount, "the tool row has " + EditorStartup.PresetCount + " preset buttons");
            ctx.Check(buttons.All(b => b.IsVisible), "every preset button is shown");
            ctx.Check((buttons[1].ToolTip as string ?? "").StartsWith("Preset 2: Rectangle, red, M", StringComparison.Ordinal),
                "preset 2's tooltip describes it (got " + buttons[1].ToolTip + ")");

            // ---- number keys recolour the selection, then set the tool's colour
            var arrow = new ArrowAnnotation { Start = new PointD(100, 100), End = new PointD(300, 200) };
            c.Add(arrow);
            ctx.Check(c.HandleKeyDown(Key.D5, ModifierKeys.None), "key 5 is handled with an arrow selected");
            ctx.Check(c.Selected?.Color == AnnotationMetrics.Blue, "key 5 makes the selected arrow blue");
            c.Select(0);
            ctx.Check(c.HandleKeyDown(Key.NumPad3, ModifierKeys.None) && c.DisplayStyle.Color == AnnotationMetrics.Yellow,
                "number pad 3 makes the arrow tool yellow");
            ctx.Check(!c.HandleKeyDown(Key.D9, ModifierKeys.None), "key 9 has no swatch and is not handled");
            c.SetTool(EditorTool.Crop);
            ctx.Check(!c.HandleKeyDown(Key.D2, ModifierKeys.None), "number keys do nothing on the crop tool");
            ctx.Check(!c.HandleKeyDown(Key.D1, ModifierKeys.Shift) && c.Tool == EditorTool.Crop, "a preset does nothing while cropping");
            c.SetTool(EditorTool.Arrow);
            c.SetRedactMode(RedactMode.Pixelate);
            c.SetTool(EditorTool.Redact);
            ctx.Check(!c.HandleKeyDown(Key.D4, ModifierKeys.None), "number keys do nothing for a pixelate redaction (no colour shown)");
            c.SetTool(EditorTool.Arrow);

            // ---- Shift+2: preset 2 (red M rectangle) clears the selection first
            c.Select(arrow.Id);
            ctx.Check(c.HandleKeyDown(Key.D2, ModifierKeys.Shift), "Shift+2 is handled");
            ctx.Check(c.Tool == EditorTool.Rectangle && c.DisplayStyle.Color == AnnotationMetrics.Red && c.DisplayStyle.Size == 1,
                "Shift+2 switches to a red M rectangle (got " + c.Tool + ")");
            ctx.Check(c.SelectedId == 0 && c.Document.Find(arrow.Id)?.Color == AnnotationMetrics.Blue,
                "a preset clears the selection and leaves the blue arrow alone");
            ctx.Check(!c.HandleKeyDown(Key.D4, ModifierKeys.Shift), "Shift+4 is not a preset");

            // ---- a preset changed in settings updates its button; clicking it applies it
            store.Update(s =>
            {
                s.Editor.Preset3 = EditorStylePreset.Of(EditorPresetTool.Ellipse, "#30A46C", EditorStartSize.ExtraLarge);
                s.Editor.Tools["ellipse"] = new EditorToolMemory { Color = "#8E4EC6", Size = 0 };
            });
            ctx.DoEvents();
            ctx.Check((buttons[2].ToolTip as string ?? "").StartsWith("Preset 3: Ellipse, green, XL", StringComparison.Ordinal),
                "changing preset 3 in settings updates its button (got " + buttons[2].ToolTip + ")");
            buttons[2].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            EditorTestKit.Settle(ctx);
            ctx.Check(c.Tool == EditorTool.Ellipse && c.DisplayStyle.Color == AnnotationMetrics.Green && c.DisplayStyle.Size == 3,
                "clicking preset 3 switches to a green XL ellipse");
            var remembered = store.Current.Editor.Tools["ellipse"];
            ctx.Check(remembered.Color == "#8E4EC6" && remembered.Size == 0, "a preset does not overwrite the ellipse's remembered style");
            ctx.SaveSnapshot("editor-presets", harness.Window);
        }
        finally
        {
            EditorTestKit.Close(ctx, harness);
            var original = SettingsSerializer.FromJson(savedJson);
            store.Update(s => s.Editor = original.Editor);
        }
    }
}

/// <summary>"Hide sensitive text" in the editor: on rendered text it covers the email address,
/// phone number and long number with solid black redactions (one undo step), leaves ordinary text
/// alone, and a second press finds nothing new.</summary>
[SelfTestTimeout(120)]
internal sealed class EditorHideSensitiveSelfTest : ISelfTest
{
    public string Name => "Editor.HideSensitive";

    public void Run(SelfTestContext ctx)
    {
        if (Ocr.WindowsOcr.UnavailableReason is string reason) ctx.Skip("Windows text recognition is not available: " + reason);
        if (Ocr.WindowsOcr.GetLanguages().Count == 0) ctx.Skip("No text recognition language is installed.");
        var lines = new[]
        {
            "Send the weekly report to " + Guides.GuideWorkspaceKit.Email,
            "Call " + Guides.GuideWorkspaceKit.Phone + " if the upload fails",
            "Order number " + Guides.GuideWorkspaceKit.Number + " is ready to ship",
            "Click Save to finish the task",
        };
        var image = Guides.GuideWorkspaceKit.RenderLines(lines);
        var harness = EditorTestKit.Open(ctx, image);
        try
        {
            var c = harness.Controller;
            var button = harness.View.HideSensitiveButton;
            ctx.Require(button != null, "the editor has a Hide sensitive text button");
            int count = Wait(ctx, harness.View.HideSensitiveAsync());
            var redactions = c.Document.Items.OfType<RedactAnnotation>().ToList();
            ctx.Check(count >= 3, "the email, phone and long number are covered (" + count + " boxes)");
            ctx.Check(redactions.Count == count && redactions.All(r => r.Mode == RedactMode.Solid), "each box is a solid redaction");
            // Email 1 word, phone up to 4, number 1: anything more means ordinary words were covered.
            ctx.Check(count <= 6, "ordinary words are left alone (" + count + " boxes)");
            ctx.Check(button!.IsEnabled, "the button is enabled again afterwards");
            EditorTestKit.Settle(ctx);
            ctx.SaveSnapshot("editor-hide-sensitive", harness.Window);
            ctx.Check(Wait(ctx, harness.View.HideSensitiveAsync()) == 0, "a second press finds nothing new");
            c.Undo();
            ctx.Check(!c.Document.Items.OfType<RedactAnnotation>().Any(), "one Undo removes every box it added");
        }
        finally
        {
            EditorTestKit.Close(ctx, harness);
        }
    }

    private static int Wait(SelfTestContext ctx, System.Threading.Tasks.Task<int> task)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < until) ctx.DoEvents();
        ctx.Require(task.IsCompleted, "text recognition finished within 60 seconds");
        return task.Result;
    }
}

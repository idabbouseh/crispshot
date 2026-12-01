using System.IO;
using CrispShot.Core.Settings;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

internal sealed class SettingsSelfTest : ISelfTest
{
    public string Name => "Foundation.Settings";

    public void Run(SelfTestContext ctx)
    {
        string file = Path.Combine(ctx.WorkDir, "settings.json");
        using (var store = SettingsStore.Load(file))
        {
            int changes = 0;
            store.Changed += (_, _) => changes++;
            store.Update(s =>
            {
                s.Capture.JpegQuality = 77;
                s.Hotkeys.Bindings["capture.region"] = "Ctrl+Alt+R";
            });
            ctx.Check(changes == 1, "Changed is raised immediately on save");
            ctx.Check(!File.Exists(file), "the write is debounced");
            store.Flush();
            ctx.Check(File.Exists(file), "Flush writes the file");
        }
        using (var reloaded = SettingsStore.Load(file))
        {
            ctx.Check(reloaded.Current.Capture.JpegQuality == 77, "a value survives a reload");
            ctx.Check(reloaded.Current.Hotkeys.Bindings["capture.region"] == "Ctrl+Alt+R", "a hotkey binding survives a reload");
        }

        File.WriteAllText(file, "{ this is not json");
        using (var corrupt = SettingsStore.Load(file))
        {
            ctx.Check(corrupt.Current.Capture.JpegQuality == 90, "a corrupt file gives defaults");
            ctx.Check(File.Exists(file + ".bad"), "a corrupt file is kept as settings.json.bad");
        }

        ctx.Note("App settings file: " + ctx.Services.Store.FilePath);
        ctx.Check(ctx.Services.Settings.Capture.SaveFolder.StartsWith(ctx.OutputDir, System.StringComparison.OrdinalIgnoreCase),
            "self-test captures go to the output folder");
    }
}

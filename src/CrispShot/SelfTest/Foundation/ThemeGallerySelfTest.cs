using System.IO;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

internal sealed class ThemeGallerySelfTest : ISelfTest
{
    public string Name => "Foundation.ThemeGallery";

    public void Run(SelfTestContext ctx)
    {
        ThemeGallery.SaveSnapshots(ctx.SnapshotDir);
        foreach (var theme in new[] { "dark", "light" })
        foreach (var part in new[] { "gallery", "window", "combo", "menu", "tooltip" })
        {
            string name = "theme-" + part + "-" + theme + ".png";
            string path = Path.Combine(ctx.SnapshotDir, name);
            bool ok = File.Exists(path) && new FileInfo(path).Length > 1000;
            ctx.Check(ok, name + " was written");
            if (ok) ctx.Note("snapshot: `snapshots/" + name + "`");
        }
    }
}

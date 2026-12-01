namespace CrispShot.Themes;

// CONTRACT STUB (see docs/PLAN.md section 6). Renders a window showing every control style in
// light and dark and writes PNG snapshots, so the look can be reviewed from CI artifacts.
public static class ThemeGallery
{
    /// <summary>Writes theme-gallery-dark.png and theme-gallery-light.png into the directory.
    /// Must be called on an STA thread with a WPF Application present.</summary>
    public static void SaveSnapshots(string outputDirectory) { }
}

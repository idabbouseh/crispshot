namespace CrispShot.SelfTest;

/// <summary>
/// A Windows-only check run by <c>CrispShot.exe --selftest &lt;dir&gt;</c>. Any public or internal
/// non-abstract class with a parameterless constructor is discovered by reflection; put feature
/// self-tests in the feature's folder. Runs on the UI thread with the app fully started.
/// </summary>
public interface ISelfTest
{
    /// <summary>Unique, stable, for example "Foundation.Clipboard" or "Editor.Export".</summary>
    string Name { get; }

    void Run(SelfTestContext ctx);
}

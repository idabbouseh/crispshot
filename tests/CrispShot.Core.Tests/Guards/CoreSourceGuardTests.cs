using System;
using System.IO;
using System.Linq;
using Xunit;

namespace CrispShot.Tests.Guards;

/// <summary>Core is compiled into the tests on every platform, so it must stay platform-neutral
/// (PLAN sections 2 and 3). This scans the sources, which catches what the Linux build cannot.</summary>
public class CoreSourceGuardTests
{
    private static readonly string[] Forbidden =
    {
        "System.Windows", "System.Drawing", "Microsoft.Win32", "DllImport", "System.Net", "System.Text.Json",
        "Span<", "HashCode.", "MathF.", "ValueTask",
    };

    internal static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CrispShot.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    [Fact]
    public void CoreUsesNoPlatformApis()
    {
        string? root = FindRepoRoot();
        if (root == null) return; // tests run from a copied output folder
        string core = Path.Combine(root, "src", "CrispShot", "Core");
        var offending = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
            .Where(x => !x.line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Where(x => Forbidden.Any(token => x.line.IndexOf(token, StringComparison.Ordinal) >= 0))
            .Select(x => x.f.Substring(root.Length + 1) + ":" + (x.i + 1) + ": " + x.line.Trim())
            .ToList();
        Assert.Empty(offending);
    }
}

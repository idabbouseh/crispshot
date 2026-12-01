#if NET
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace CrispShot.Tests.Guards;

/// <summary>
/// Enforces PLAN rules 1 to 3 on the built exe (path in CRISPSHOT_EXE, set by build.sh and CI):
/// no networking types, no networking DLL imports, no keyboard or mouse hooks, nothing but the exe
/// in the output folder. System.Reflection.Metadata is in-box only on net10.0, hence #if NET.
/// </summary>
public class ExeGuardTests
{
    private static readonly string[] ForbiddenNamespaces = { "System.Net", "System.Web", "Windows.Networking", "Windows.Web" };
    private static readonly string[] ForbiddenModules = { "ws2_32", "winhttp", "wininet", "urlmon" };

    private static string? ExePath()
    {
        string? path = Environment.GetEnvironmentVariable("CRISPSHOT_EXE");
        // On a developer machine the guards may be skipped, but in CI they must never pass vacuously.
        bool ci = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")) ||
                  !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"));
        if (string.IsNullOrEmpty(path))
        {
            Assert.False(ci, "CRISPSHOT_EXE must point to the built exe when the guards run in CI.");
            return null;
        }
        Assert.True(File.Exists(path), "CRISPSHOT_EXE is set but the file does not exist: " + path);
        return path;
    }

    private static T WithMetadata<T>(string path, Func<MetadataReader, T> read)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        return read(pe.GetMetadataReader());
    }

    internal static bool IsForbiddenNamespace(string ns) =>
        ForbiddenNamespaces.Any(f => ns == f || ns.StartsWith(f + ".", StringComparison.Ordinal));

    [Fact]
    public void ReferencesNoNetworkingTypes()
    {
        var exe = ExePath();
        if (exe == null) return;
        var offending = WithMetadata(exe, md => md.TypeReferences
            .Select(h => md.GetTypeReference(h))
            .Select(t => md.GetString(t.Namespace) + "." + md.GetString(t.Name))
            .Where(full => IsForbiddenNamespace(full.Substring(0, Math.Max(0, full.LastIndexOf('.')))))
            .ToList());
        Assert.Empty(offending);
    }

    [Fact]
    public void ReferencesNoNetworkingAssemblies()
    {
        var exe = ExePath();
        if (exe == null) return;
        var names = WithMetadata(exe, md => md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)).ToList());
        Assert.DoesNotContain(names, n => IsForbiddenNamespace(n));
        Assert.Contains("PresentationFramework", names);
    }

    [Fact]
    public void ImportsNoNetworkingDlls()
    {
        var exe = ExePath();
        if (exe == null) return;
        var modules = WithMetadata(exe, md => Enumerable.Range(1, md.GetTableRowCount(TableIndex.ModuleRef))
            .Select(i => md.GetString(md.GetModuleReference(MetadataTokens.ModuleReferenceHandle(i)).Name))
            .ToList());
        Assert.Contains(modules, m => m.StartsWith("user32", StringComparison.OrdinalIgnoreCase));
        foreach (var m in modules)
        {
            string stem = Path.GetFileNameWithoutExtension(m).ToLowerInvariant();
            Assert.DoesNotContain(stem, ForbiddenModules);
        }
    }

    [Fact]
    public void ImportsNoHooks()
    {
        var exe = ExePath();
        if (exe == null) return;
        var imports = WithMetadata(exe, md => md.MethodDefinitions
            .Select(h => md.GetMethodDefinition(h))
            .Select(m => m.GetImport())
            .Where(i => !i.Module.IsNil)
            .Select(i => md.GetString(i.Name))
            .ToList());
        Assert.NotEmpty(imports);
        Assert.DoesNotContain(imports, n => n.StartsWith("SetWindowsHookEx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OutputFolderContainsOnlyTheExe()
    {
        var exe = ExePath();
        if (exe == null) return;
        var files = Directory.GetFiles(Path.GetDirectoryName(exe)!).Select(Path.GetFileName).ToList();
        Assert.Equal(new List<string?> { Path.GetFileName(exe) }, files);
    }

    [Theory]
    [InlineData("System.Net.Http", true)]
    [InlineData("System.Net", true)]
    [InlineData("System.Web", true)]
    [InlineData("Windows.Web.Http", true)]
    [InlineData("System.Network", false)]
    [InlineData("System.Windows", false)]
    public void NamespaceFilterMatchesWholeSegments(string ns, bool forbidden) => Assert.Equal(forbidden, IsForbiddenNamespace(ns));
}
#endif

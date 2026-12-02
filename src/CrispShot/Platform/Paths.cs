using System;
using System.Diagnostics;
using System.IO;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>Every location the app reads or writes (PLAN rule 5): the captures folder,
/// %APPDATA%\CrispShot for settings and %LOCALAPPDATA%\CrispShot for logs and temp files. The
/// Microsoft Store copy keeps settings, logs and temp files in its package's own folders instead
/// (%LOCALAPPDATA%\Packages\&lt;family&gt;\LocalState and LocalCache), which Windows removes on
/// uninstall; captures still go to Pictures\CrispShot.</summary>
public static class Paths
{
    private static string? _appDataDir;
    private static string? _localDir;

    public static string ExePath { get; } = Process.GetCurrentProcess().MainModule?.FileName
        ?? typeof(Paths).Assembly.Location;

    public static string ExeDir => Path.GetDirectoryName(ExePath) ?? Environment.CurrentDirectory;

    /// <summary>%APPDATA%\CrispShot (Store copy: the package's LocalState folder).</summary>
    public static string AppDataDir => _appDataDir ??= PackageInfo.DataRoot is string root
        ? Path.Combine(root, "LocalState")
        : UnpackagedAppDataDir;

    /// <summary>%LOCALAPPDATA%\CrispShot (Store copy: the package's LocalCache folder).</summary>
    public static string LocalDir => _localDir ??= PackageInfo.DataRoot is string root
        ? Path.Combine(root, "LocalCache")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);

    /// <summary>Where the portable exe keeps its settings, whichever copy is running.</summary>
    public static string UnpackagedAppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);

    public static string PortableSettingsFile => Path.Combine(ExeDir, "settings.json");

    /// <summary>True when a settings.json next to the exe is used instead of %APPDATA%. Never for
    /// the Store copy, whose install folder is read-only.</summary>
    public static bool IsPortable => _appDataDir == null && !PackageInfo.IsPackaged && File.Exists(PortableSettingsFile);

    /// <summary>The folder a relative captures folder is resolved against: next to the exe for the
    /// portable copy, Pictures for the Store copy (its install folder is read-only).</summary>
    public static string RelativeCaptureBase => PackageInfo.IsPackaged
        ? Path.GetDirectoryName(DefaultCaptureDir) ?? ExeDir
        : ExeDir;

    public static string SettingsFile => IsPortable ? PortableSettingsFile : Path.Combine(AppDataDir, "settings.json");

    public static string LogDir => Path.Combine(LocalDir, "logs");

    public static string TempDir => Path.Combine(LocalDir, "temp");

    /// <summary>Pictures\CrispShot (follows a redirected Pictures folder, for example OneDrive).</summary>
    public static string DefaultCaptureDir
    {
        get
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(pictures))
                pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            return Path.Combine(pictures, AppInfo.Name);
        }
    }

    /// <summary>First start of the Store copy on a PC where the portable exe was used: copies the
    /// portable copy's settings (shortcuts, captures folder, preferences) so nothing has to be set
    /// up again. The original file is left alone. Returns true when a file was copied.</summary>
    public static bool ImportUnpackagedSettings()
    {
        if (!PackageInfo.IsPackaged || _appDataDir != null) return false;
        string target = SettingsFile;
        if (File.Exists(target)) return false;
        string source = Path.Combine(UnpackagedAppDataDir, "settings.json");
        if (!File.Exists(source)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, false);
        Log.Info("Copied the settings of the portable copy into the Store copy's folder.");
        return true;
    }

    /// <summary>Redirects settings, logs and temp files (the self-test uses its output folder so
    /// it never touches the user's real settings).</summary>
    public static void OverrideRoots(string appDataDir, string localDir)
    {
        _appDataDir = Path.GetFullPath(appDataDir);
        _localDir = Path.GetFullPath(localDir);
        Log.Reset();
    }

    /// <summary>The captures folder from settings: empty means <see cref="DefaultCaptureDir"/>;
    /// environment variables are expanded; a relative path is relative to <see cref="RelativeCaptureBase"/>.</summary>
    public static string ResolveCaptureFolder(CaptureSettings capture)
    {
        string folder = (capture.SaveFolder ?? "").Trim();
        if (folder.Length == 0) return DefaultCaptureDir;
        folder = Environment.ExpandEnvironmentVariables(folder);
        try
        {
            return Path.IsPathRooted(folder) ? Path.GetFullPath(folder) : Path.GetFullPath(Path.Combine(RelativeCaptureBase, folder));
        }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
        {
            Log.Warn("Captures folder setting is not a valid path; using the default folder.", ex);
            return DefaultCaptureDir;
        }
    }

    /// <summary>
    /// The full path for a new capture or recording, from the settings: folder, monthly subfolder,
    /// name pattern (<paramref name="pattern"/> overrides the screenshot pattern, for example
    /// <see cref="FileNameTemplate.DefaultRecordingPattern"/>), extension and uniqueness.
    /// The folder is not created.
    /// </summary>
    /// <param name="reserved">Optional extra test for paths that are taken but not yet on disk
    /// (a save still running in the background).</param>
    public static string ResolveSavePath(CaptureSettings capture, FileNameContext context, string extension,
        string? pattern = null, Func<string, bool>? reserved = null)
    {
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        Func<string, bool> exists = reserved == null ? File.Exists : p => File.Exists(p) || reserved(p);
        return FileNameTemplate.BuildSavePath(ResolveCaptureFolder(capture), capture.MonthlySubfolders,
            pattern ?? capture.FileNamePattern, extension, context, exists);
    }

    /// <summary>The image extension for the configured format, with the dot.</summary>
    public static string ImageExtension(CaptureSettings capture) => capture.ImageFormat == ImageFormat.Jpg ? ".jpg" : ".png";

    /// <summary>A new, unused path in <see cref="TempDir"/> (the folder is created, the file is not).</summary>
    public static string NewTempFile(string extension)
    {
        Directory.CreateDirectory(TempDir);
        string ext = extension.StartsWith(".", StringComparison.Ordinal) ? extension : "." + extension;
        return Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ext);
    }

    /// <summary>Deletes temp files older than the given age. Best effort.</summary>
    public static void CleanTemp(TimeSpan olderThan)
    {
        try
        {
            if (!Directory.Exists(TempDir)) return;
            foreach (var file in Directory.GetFiles(TempDir))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > olderThan) File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not clean the temp folder.", ex);
        }
    }

    /// <summary>Opens Explorer on the folder, selecting the file when one is given.</summary>
    public static void RevealInExplorer(string path)
    {
        if (File.Exists(path))
        {
            IntPtr pidl = Shell32.ILCreateFromPath(path);
            if (pidl != IntPtr.Zero)
            {
                try
                {
                    int hr = Shell32.SHOpenFolderAndSelectItems(pidl, 0, null, 0);
                    if (hr >= 0) return;
                    Log.Warn("SHOpenFolderAndSelectItems failed with 0x" + hr.ToString("X8"));
                }
                finally
                {
                    Shell32.ILFree(pidl);
                }
            }
            path = Path.GetDirectoryName(path)!;
        }
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }
}

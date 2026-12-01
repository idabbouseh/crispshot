using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace CrispShot.Platform;

/// <summary>
/// Rolling text log in <see cref="Paths.LogDir"/>: the current file plus two older ones, 1 MB
/// each. Privacy rule: never log window titles, clipboard contents, recognised text or image
/// contents. Sizes, counts, error codes and file paths are fine.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private const int KeepFiles = 3;
    private static readonly object Gate = new object();
    private static string? _file;

    public static string? CurrentFile => _file;

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        var sb = new StringBuilder();
        sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
          .Append(' ').Append(level.PadRight(5))
          .Append(" [").Append(Thread.CurrentThread.ManagedThreadId.ToString(CultureInfo.InvariantCulture)).Append("] ")
          .Append(message);
        if (ex != null) sb.Append(Environment.NewLine).Append("    ").Append(ex);
        sb.Append(Environment.NewLine);
        string line = sb.ToString();
        System.Diagnostics.Debug.Write(line);
        lock (Gate)
        {
            try
            {
                string file = _file ??= Path.Combine(Paths.LogDir, AppInfo.Name.ToLowerInvariant() + ".log");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytes) Roll(file);
                File.AppendAllText(file, line, Encoding.UTF8);
            }
            catch (Exception)
            {
                // Logging must never take the app down (disk full, folder locked by a scanner, ...).
            }
        }
    }

    /// <summary>Starts writing to a new location. Used after <see cref="Paths.OverrideRoots"/>.</summary>
    internal static void Reset()
    {
        lock (Gate) _file = null;
    }

    private static void Roll(string file)
    {
        string dir = Path.GetDirectoryName(file)!;
        string stem = Path.GetFileNameWithoutExtension(file);
        for (int i = KeepFiles - 1; i >= 1; i--)
        {
            string older = Path.Combine(dir, stem + "." + i + ".log");
            string newer = i == 1 ? file : Path.Combine(dir, stem + "." + (i - 1) + ".log");
            if (File.Exists(older)) File.Delete(older);
            if (File.Exists(newer)) File.Move(newer, older);
        }
    }
}

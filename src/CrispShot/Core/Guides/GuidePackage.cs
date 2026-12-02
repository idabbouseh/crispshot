using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using CrispShot.Core.Geometry;
using CrispShot.Core.Json;

namespace CrispShot.Core.Guides;

/// <summary>A <c>.crispguide</c> file could not be read. The message is plain English and can
/// be shown to the user.</summary>
public sealed class GuidePackageException : Exception
{
    public GuidePackageException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Saves and loads a <c>.crispguide</c> file: a zip with <c>guide.json</c>,
/// <c>steps/NNN.png</c> and <c>steps/NNN.annotations.json</c> (NNN is the step's position,
/// from 001). Output is deterministic: fixed entry order and timestamps. Loading ignores unknown
/// fields and entries; a missing or damaged entry gives a <see cref="GuidePackageException"/>.
/// Burning redactions into the images is the caller's job (it needs pixel rendering).</summary>
public static class GuidePackage
{
    public const string Extension = ".crispguide";
    public const string GuideEntry = "guide.json";
    public const int FormatVersion = 1;
    private const string FormatName = "crispguide";

    /// <summary>Largest entry we agree to read, so a hostile file cannot exhaust memory.</summary>
    private const long MaxEntryBytes = 256L * 1024 * 1024;

    public static void Save(Stream zip, Guide guide, IStepContent content)
    {
        if (zip == null) throw new ArgumentNullException(nameof(zip));
        if (guide == null) throw new ArgumentNullException(nameof(guide));
        if (content == null) throw new ArgumentNullException(nameof(content));
        var files = new List<KeyValuePair<string, byte[]>>();
        var root = new JsonObject();
        root.Set("format", FormatName);
        root.Set("version", FormatVersion);
        root.Set("title", guide.Title ?? "");
        root.Set("mode", guide.Mode.ToString());
        root.Set("created", FormatDate(guide.Created));
        root.Set("tester", guide.Tester ?? "");
        root.Set("environment", guide.Environment ?? "");
        root.Set("testCase", guide.TestCase ?? "");
        var hide = new List<object?>();
        foreach (var t in guide.AlwaysHide) if (!string.IsNullOrWhiteSpace(t)) hide.Add(t);
        root.Set("alwaysHide", hide);
        var steps = new List<object?>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < guide.Steps.Count; i++)
        {
            var s = guide.Steps[i];
            if (string.IsNullOrEmpty(s.Id) || !ids.Add(s.Id)) throw new ArgumentException("Every step needs a unique id.", nameof(guide));
            var o = new JsonObject();
            o.Set("id", s.Id);
            o.Set("note", s.IsNote);
            o.Set("title", s.Title ?? "");
            o.Set("description", s.Description ?? "");
            o.Set("time", FormatDate(s.Time));
            o.Set("width", s.ImageWidth);
            o.Set("height", s.ImageHeight);
            if (s.Click is PointI click) o.Set("click", new List<object?> { click.X, click.Y });
            o.Set("expected", s.Expected ?? "");
            o.Set("actual", s.Actual ?? "");
            o.Set("comment", s.Comment ?? "");
            o.Set("status", s.Status.ToString());
            string stem = "steps/" + (i + 1).ToString("000", CultureInfo.InvariantCulture);
            if (!s.IsNote)
            {
                var png = content.GetPng(s.Id);
                if (png != null && png.Length > 0)
                {
                    o.Set("image", stem + ".png");
                    files.Add(new KeyValuePair<string, byte[]>(stem + ".png", png));
                }
                var json = content.GetAnnotationsJson(s.Id);
                if (!string.IsNullOrEmpty(json))
                {
                    o.Set("annotations", stem + ".annotations.json");
                    files.Add(new KeyValuePair<string, byte[]>(stem + ".annotations.json", Utf8(json!)));
                }
            }
            steps.Add(o);
        }
        root.Set("steps", steps);
        var writer = new ZipWriter();
        writer.Add(GuideEntry, Utf8(JsonText.Serialize(root, indented: true)), compress: true);
        // PNG is already compressed; storing it saves time and changes nothing in size.
        foreach (var f in files) writer.Add(f.Key, f.Value, compress: !f.Key.EndsWith(".png", StringComparison.Ordinal));
        writer.WriteTo(zip);
    }

    public static Guide Load(Stream zip, out IStepContent content)
    {
        if (zip == null) throw new ArgumentNullException(nameof(zip));
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is ArgumentException || ex is NotSupportedException)
        {
            throw new GuidePackageException("This file is not a CrispShot guide, or it is damaged.", ex);
        }
        using (archive)
        {
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in archive.Entries) entries[e.FullName.Replace('\\', '/')] = e;
            if (!entries.TryGetValue(GuideEntry, out var guideEntry))
                throw new GuidePackageException("This file is not a CrispShot guide: guide.json is missing.");
            object? parsed;
            try
            {
                parsed = JsonText.Parse(Encoding.UTF8.GetString(ReadEntry(guideEntry, "guide.json")));
            }
            catch (JsonException ex)
            {
                throw new GuidePackageException("The guide file is damaged: guide.json is not valid JSON.", ex);
            }
            if (parsed is not JsonObject root) throw new GuidePackageException("The guide file is damaged: guide.json has no guide in it.");
            if (Str(root, "format") is string format && format.Length > 0 && format != FormatName)
                throw new GuidePackageException("This file is not a CrispShot guide.");
            long version = Long(root, "version", FormatVersion);
            if (version > FormatVersion)
                throw new GuidePackageException("This guide was saved by a newer version of CrispShot. Update CrispShot to open it.");

            var guide = new Guide
            {
                Title = Str(root, "title") ?? "",
                Mode = EnumValue(root, "mode", GuideMode.HowTo),
                Created = ParseDate(Str(root, "created")),
                Tester = Str(root, "tester") ?? "",
                Environment = Str(root, "environment") ?? "",
                TestCase = Str(root, "testCase") ?? "",
            };
            if (root.TryGetValue("alwaysHide", out var h) && h is List<object?> hide)
            {
                foreach (var t in hide) if (t is string s && !string.IsNullOrWhiteSpace(s)) guide.AlwaysHide.Add(s);
            }
            var store = new MemoryStepContent();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetValue("steps", out var st) && st is List<object?> steps)
            {
                foreach (var item in steps)
                {
                    if (item is not JsonObject o) continue;
                    var step = ReadStep(o);
                    if (step.Id.Length == 0 || !ids.Add(step.Id))
                    {
                        step.Id = GuideStep.NewId();
                        ids.Add(step.Id);
                    }
                    int number = guide.Steps.Count + 1;
                    if (!step.IsNote)
                    {
                        if (Str(o, "image") is string image && image.Length > 0)
                            store.SetPng(step.Id, ReadNamed(entries, image, number, "image"));
                        if (Str(o, "annotations") is string ann && ann.Length > 0)
                            store.SetAnnotationsJson(step.Id, Encoding.UTF8.GetString(ReadNamed(entries, ann, number, "annotations")));
                    }
                    guide.Steps.Add(step);
                }
            }
            content = store;
            return guide;
        }
    }

    private static GuideStep ReadStep(JsonObject o)
    {
        var step = new GuideStep
        {
            Id = Str(o, "id") ?? "",
            IsNote = o.TryGetValue("note", out var n) && n is bool b && b,
            Title = Str(o, "title") ?? "",
            Description = Str(o, "description") ?? "",
            Time = ParseDate(Str(o, "time")),
            ImageWidth = (int)Math.Max(0, Math.Min(int.MaxValue, Long(o, "width", 0))),
            ImageHeight = (int)Math.Max(0, Math.Min(int.MaxValue, Long(o, "height", 0))),
            Expected = Str(o, "expected") ?? "",
            Actual = Str(o, "actual") ?? "",
            Comment = Str(o, "comment") ?? "",
            Status = EnumValue(o, "status", StepStatus.NotRun),
        };
        if (o.TryGetValue("click", out var c) && c is List<object?> xy && xy.Count == 2 && xy[0] is long x && xy[1] is long y &&
            x >= int.MinValue && x <= int.MaxValue && y >= int.MinValue && y <= int.MaxValue)
        {
            step.Click = new PointI((int)x, (int)y);
        }
        return step;
    }

    private static byte[] ReadNamed(Dictionary<string, ZipArchiveEntry> entries, string name, int number, string what)
    {
        string label = "step " + number.ToString(CultureInfo.InvariantCulture) + "'s " + what;
        if (!entries.TryGetValue(name.Replace('\\', '/'), out var entry))
            throw new GuidePackageException("The guide file is damaged: " + label + " is missing (" + name + ").");
        return ReadEntry(entry, label);
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, string label)
    {
        if (entry.Length > MaxEntryBytes) throw new GuidePackageException("The guide file is damaged: " + label + " is too large.");
        try
        {
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is NotSupportedException)
        {
            throw new GuidePackageException("The guide file is damaged: " + label + " cannot be read.", ex);
        }
    }

    private static string? Str(JsonObject o, string name) => o.TryGetValue(name, out var v) && v is string s ? s : null;

    private static long Long(JsonObject o, string name, long fallback) =>
        o.TryGetValue(name, out var v) ? v switch { long l => l, double d when !double.IsNaN(d) && Math.Abs(d) < 9e18 => (long)d, _ => fallback } : fallback;

    private static T EnumValue<T>(JsonObject o, string name, T fallback) where T : struct =>
        Str(o, name) is string s && Enum.TryParse(s, true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;

    private static string FormatDate(DateTime d) => d.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseDate(string? s) =>
        s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : default;

    private static byte[] Utf8(string s) => new UTF8Encoding(false).GetBytes(s);
}

/// <summary>Writes a zip with fixed entry order and timestamps, so the same input always gives
/// the same bytes. Built in memory, so the output stream need not be seekable and Office never
/// sees data descriptors.</summary>
internal sealed class ZipWriter
{
    // DOS time cannot hold anything before 1980; a fixed date keeps output reproducible.
    private static readonly DateTimeOffset FixedTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly List<(string Name, byte[] Data, bool Compress)> _entries = new List<(string, byte[], bool)>();

    public void Add(string name, byte[] data, bool compress = true) => _entries.Add((name, data, compress));

    public void Add(string name, string text, bool compress = true) => Add(name, new UTF8Encoding(false).GetBytes(text), compress);

    public void WriteTo(Stream output)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var e in _entries)
            {
                var entry = zip.CreateEntry(e.Name, e.Compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                entry.LastWriteTime = FixedTime;
                using var s = entry.Open();
                s.Write(e.Data, 0, e.Data.Length);
            }
        }
        ms.Position = 0;
        ms.CopyTo(output);
    }
}

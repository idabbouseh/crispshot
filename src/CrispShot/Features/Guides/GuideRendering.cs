using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CrispShot.Core.Annotations;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Features.Editor;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Guides;

/// <summary>Flattened step images for an exporter, by step id.</summary>
internal sealed class MemoryStepImages : IStepImages
{
    private readonly Dictionary<string, byte[]> _png = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    public void Set(string stepId, byte[] png) => _png[stepId] = png;

    public byte[]? GetFlattenedPng(string stepId) => _png.TryGetValue(stepId, out var b) ? b : null;
}

/// <summary>
/// Step images through the editor's own export path (the same visuals the canvas shows,
/// rendered at image resolution), so exports and saved guides look exactly like the editor.
/// Decoding and encoding run on background threads; WPF rendering needs the UI thread.
/// </summary>
internal sealed class GuideRendering
{
    private readonly AppServices _services;
    // Burning redactions renders on the UI thread; autosave asks again and again for the same steps.
    private readonly Dictionary<string, (byte[] Png, string Json, byte[] OutPng, string? OutJson)> _burned =
        new Dictionary<string, (byte[], string, byte[], string?)>(StringComparer.Ordinal);

    public GuideRendering(AppServices services) => _services = services;

    public static PixelBuffer Decode(byte[] png)
    {
        using var ms = new MemoryStream(png, writable: false);
        return ImageCodec.Load(ms);
    }

    /// <summary>The image with the annotations (and crop) drawn exactly as the editor exports it. UI thread.</summary>
    public PixelBuffer Flatten(PixelBuffer image, AnnotationDocument? annotations)
    {
        using var session = new EditorSession(image, _services, null, annotations);
        return session.Export();
    }

    /// <summary>Every step image with its markup burned in, for an export.</summary>
    public async Task<MemoryStepImages> FlattenAllAsync(GuideDocument doc, IProgress<int>? progress = null)
    {
        var result = new MemoryStepImages();
        int done = 0;
        foreach (var step in doc.Guide.Steps.ToList())
        {
            progress?.Report(done++);
            if (step.IsNote || doc.GetPng(step.Id) is not byte[] png) continue;
            var annotations = doc.GetAnnotations(step.Id);
            if (annotations == null || (annotations.Items.Count == 0 && !annotations.IsCropped))
            {
                result.Set(step.Id, png);
                continue;
            }
            var image = await Task.Run(() => Decode(png));
            var flat = Flatten(image, annotations);
            result.Set(step.Id, await Task.Run(() => ImageCodec.EncodePng(flat)));
        }
        return result;
    }

    /// <summary>
    /// The step's image with its redactions burned in and its annotations without them (other
    /// markup and the crop stay editable). Null when the step has no redaction.
    /// </summary>
    public async Task<(byte[] Png, string? Json)?> BurnRedactionsAsync(string stepId, byte[] png, string? json, bool sync = false)
    {
        if (json == null || json.IndexOf("\"Redact\"", StringComparison.Ordinal) < 0) return null;
        if (_burned.TryGetValue(stepId, out var cached) && ReferenceEquals(cached.Png, png) && cached.Json == json)
            return (cached.OutPng, cached.OutJson);
        AnnotationDocument doc;
        try
        {
            doc = AnnotationSerializer.FromJson(json);
        }
        catch (Exception ex) when (ex is FormatException || ex is Core.Json.JsonException)
        {
            return null;
        }
        var redactions = doc.Items.OfType<RedactAnnotation>().ToList();
        if (redactions.Count == 0) return null;
        var only = new AnnotationDocument(doc.ImageSize);
        foreach (var r in redactions) new AddCommand(r.Clone()).Apply(only);
        var rest = new AnnotationDocument(doc.ImageSize);
        foreach (var a in doc.Items.Where(a => a is not RedactAnnotation)) new AddCommand(a.Clone()).Apply(rest);
        if (doc.IsCropped) new CropCommand(doc.Crop).Apply(rest);
        string? outJson = rest.Items.Count == 0 && !rest.IsCropped ? null : AnnotationSerializer.ToJson(rest);

        var image = await Off(() => Decode(png), sync);
        var burned = Flatten(image, only);
        byte[] outPng = await Off(() => ImageCodec.EncodePng(burned), sync);
        _burned[stepId] = (png, json, outPng, outJson);
        return (outPng, outJson);
    }

    /// <summary>Background work, or the same work right here when the caller must not wait on the UI thread (exit).</summary>
    private static Task<T> Off<T>(Func<T> work, bool sync) => sync ? Task.FromResult(work()) : Task.Run(work);

    /// <summary>The guide's content with every redaction burned in (what goes into a file).
    /// Returns the content and the ids of the steps that changed.</summary>
    public async Task<(MemoryStepContent Content, List<string> Changed)> BurnAllAsync(GuideDocument doc, bool sync = false)
    {
        var content = new MemoryStepContent();
        var changed = new List<string>();
        foreach (var step in doc.Guide.Steps.ToList())
        {
            byte[]? png = doc.GetPng(step.Id);
            string? json = doc.GetAnnotationsJson(step.Id);
            if (png != null && await BurnRedactionsAsync(step.Id, png, json, sync) is { } burned)
            {
                png = burned.Png;
                json = burned.Json;
                changed.Add(step.Id);
            }
            content.SetPng(step.Id, png);
            content.SetAnnotationsJson(step.Id, json);
        }
        return (content, changed);
    }
}

/// <summary>Where guides are saved and how a .crispguide file is written and read.</summary>
internal static class GuideFiles
{
    public const string FolderName = "Guides";
    private const string OriginSuffix = ".origin";

    /// <summary>Lets the self-test use its own autosave folder.</summary>
    internal static string? AutosaveFolderOverride { get; set; }

    /// <summary>%LOCALAPPDATA%\CrispShot\guides: the working copy of an open guide.</summary>
    public static string AutosaveFolder => AutosaveFolderOverride ?? Path.Combine(Paths.LocalDir, "guides");

    public static string GuidesFolder(AppServices services) =>
        Path.Combine(Paths.ResolveCaptureFolder(services.Settings.Capture), FolderName);

    public static string AutosavePath(GuideDocument doc) => Path.Combine(AutosaveFolder, doc.Id + GuidePackage.Extension);

    /// <summary>Writes the package next to its target first, then swaps it in, so a failed write
    /// never leaves a broken file behind.</summary>
    public static void Write(string path, Guide guide, IStepContent content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + ".tmp";
        try
        {
            using (var stream = File.Create(temp)) GuidePackage.Save(stream, guide, content);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static (Guide Guide, IStepContent Content) Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var guide = GuidePackage.Load(stream, out var content);
        return (guide, content);
    }

    /// <summary>Remembers which file an autosaved working copy belongs to (none: never saved).</summary>
    public static void WriteOrigin(string autosavePath, string? original)
    {
        string side = autosavePath + OriginSuffix;
        if (original == null)
        {
            if (File.Exists(side)) File.Delete(side);
        }
        else File.WriteAllText(side, original);
    }

    public static string? ReadOrigin(string autosavePath)
    {
        string side = autosavePath + OriginSuffix;
        try
        {
            return File.Exists(side) ? File.ReadAllText(side).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Working copies left behind by a run that ended with a guide open, newest first.</summary>
    public static IReadOnlyList<string> Recoverable(string? exceptId = null)
    {
        try
        {
            if (!Directory.Exists(AutosaveFolder)) return new string[0];
            return Directory.GetFiles(AutosaveFolder, "*" + GuidePackage.Extension)
                .Where(f => exceptId == null || !string.Equals(Path.GetFileNameWithoutExtension(f), exceptId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Warn("Could not look for guides to recover (" + ex.GetType().Name + ").");
            return new string[0];
        }
    }

    public static void DeleteWorkingCopy(string autosavePath)
    {
        try
        {
            if (File.Exists(autosavePath)) File.Delete(autosavePath);
            WriteOrigin(autosavePath, null);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Warn("Could not remove a guide's working copy (" + ex.GetType().Name + ").");
        }
    }
}

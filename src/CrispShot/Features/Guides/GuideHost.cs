using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Features.Ocr;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Guides;

internal enum GuideExportFormat { Word, PowerPoint, WebPage, Markdown, Clipboard }

/// <summary>One text the sensitive data check found, with a small preview of where.</summary>
internal sealed class SensitiveFinding
{
    public SensitiveFinding(string stepId, int stepNumber, SensitiveMatch match, BitmapSource? preview)
    {
        StepId = stepId;
        StepNumber = stepNumber;
        Match = match;
        Preview = preview;
    }

    public string StepId { get; }
    public int StepNumber { get; }
    public SensitiveMatch Match { get; }
    public BitmapSource? Preview { get; }
    public bool Selected { get; set; } = true;
}

/// <summary>
/// The guide open in the main window (flows 4 to 7): replaces the saving fallback of
/// <see cref="IGuideWorkspace"/>, saves and opens .crispguide files, keeps a working copy in the
/// autosave folder while a guide is open, exports, and runs the sensitive data check. The Guide
/// view is its UI. One guide is open at a time. UI thread only.
/// </summary>
internal sealed class GuideHost : IGuideWorkspace
{
    public static readonly TimeSpan AutosaveDelay = TimeSpan.FromSeconds(2);

    private readonly AppServices _services;
    private readonly DispatcherTimer _autosave;
    private Task _autosaving = Task.FromResult(0);

    public GuideHost(AppServices services)
    {
        _services = services;
        Rendering = new GuideRendering(services);
        _autosave = new DispatcherTimer { Interval = AutosaveDelay };
        _autosave.Tick += (_, _) =>
        {
            _autosave.Stop();
            _ = AutosaveAsync();
        };
    }

    public GuideRendering Rendering { get; }

    /// <summary>The open guide, or null.</summary>
    public GuideDocument? Current { get; private set; }

    /// <summary>The main window shows the guide (rather than an image of the workspace).</summary>
    public bool Shown { get; private set; }

    /// <summary>A guide was opened or closed, or shown or hidden.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Set by the Guide view: writes the selected step's markup from the editor into the
    /// document. Called before saving, exporting and checking.</summary>
    public Action? CommitLive { get; set; }

    /// <summary>The selected step's editor session, when it has one (the sensitive data check adds
    /// its redactions there, so they can be undone in the editor).</summary>
    public Func<string, Editor.EditorSession?>? LiveSession { get; set; }

    /// <summary>The Guide view reloads the selected step after its image changed (redactions burned in on save).</summary>
    public event Action<IReadOnlyCollection<string>>? StepsReplaced;

    /// <summary>The guide's last autosave (self-test).</summary>
    internal Task Autosaving => _autosaving;

    // ------------------------------------------------------------------ open, show, close

    /// <summary>A finished recording: opens it for editing in the main window.</summary>
    public void Open(Guide guide, IStepContent content)
    {
        if (guide.Steps.Count == 0)
        {
            _services.Toasts.ShowMessage("Guide not saved", "No steps were captured.", ToastKind.Info);
            return;
        }
        _ = OpenDocumentAsync(GuideDocument.From(guide, content));
    }

    public async Task OpenDocumentAsync(GuideDocument doc)
    {
        await PutAwayCurrentAsync();
        Current = doc;
        doc.Changed += OnDocumentChanged;
        Shown = true;
        Log.Info("Guide opened (" + doc.Guide.Steps.Count + " steps).");
        StateChanged?.Invoke(this, EventArgs.Empty);
        _services.MainWindow.Show();
        _autosaving = AutosaveAsync();
    }

    /// <summary>Opens a .crispguide file (read off the UI thread).</summary>
    public async Task<bool> OpenFileAsync(string path)
    {
        string full = Path.GetFullPath(path);
        if (Current?.FilePath != null && string.Equals(Current.FilePath, full, StringComparison.OrdinalIgnoreCase))
        {
            Show();
            return true;
        }
        try
        {
            var (guide, content) = await Task.Run(() => GuideFiles.Read(full));
            await OpenDocumentAsync(GuideDocument.From(guide, content, full));
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException || ex is InvalidDataException)
        {
            Log.Warn("Could not open a guide file (" + ex.GetType().Name + ").");
            _services.Toasts.ShowMessage("Could not open the guide", "The file is missing, locked or not a guide " + AppInfo.Name + " can read.", ToastKind.Error);
            return false;
        }
    }

    /// <summary>"Open guide": asks for a .crispguide file in the Guides folder.</summary>
    public void PromptOpen()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open guide",
            Filter = "Guides (*" + GuidePackage.Extension + ")|*" + GuidePackage.Extension,
            InitialDirectory = ExistingFolder(GuideFiles.GuidesFolder(_services)),
        };
        if (dialog.ShowDialog() == true) _ = OpenFileAsync(dialog.FileName);
    }

    public void Show()
    {
        if (Current == null) return;
        if (!Shown)
        {
            Shown = true;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        _services.MainWindow.Show();
    }

    /// <summary>The main window shows an image instead; the guide stays open.</summary>
    public void Hide()
    {
        if (!Shown) return;
        Shown = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes the guide and removes its working copy (the view asked about unsaved changes first).</summary>
    public void Close()
    {
        var doc = Current;
        if (doc == null) return;
        _autosave.Stop();
        doc.Changed -= OnDocumentChanged;
        Current = null;
        Shown = false;
        // A pending autosave must not write the working copy again after it is removed.
        _autosaving.ContinueWith(_ => GuideFiles.DeleteWorkingCopy(GuideFiles.AutosavePath(doc)), TaskScheduler.Default);
        Log.Info("Guide closed.");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Before another guide opens: keeps the open one in a file (its own, or a new one
    /// in the Guides folder when it was never saved), so nothing is lost, then closes it.</summary>
    private async Task PutAwayCurrentAsync()
    {
        var doc = Current;
        if (doc == null) return;
        CommitLive?.Invoke();
        if (doc.IsDirty)
        {
            string path = doc.FilePath ?? NewGuidePath(doc.Guide);
            if (await SaveToAsync(path))
                _services.Toasts.ShowMessage("Guide saved", "The guide that was open was saved as " + Path.GetFileName(path) + " in the Guides folder.", ToastKind.Info);
            else return;
        }
        Close();
    }

    // ------------------------------------------------------------------ save

    /// <summary>A new, unused file name in the Guides folder.</summary>
    public string NewGuidePath(Guide guide)
    {
        string folder = GuideFiles.GuidesFolder(_services);
        string name = FileNameTemplate.Sanitize(guide.Title.Trim().Length > 0 ? guide.Title.Trim()
            : "Guide " + guide.Created.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture));
        return FileNameTemplate.MakeUnique(Path.Combine(folder, name + GuidePackage.Extension), File.Exists);
    }

    /// <summary>Save: to the guide's file, or asks for one the first time (and for Save as).</summary>
    public async Task<bool> SaveAsync(bool saveAs = false)
    {
        var doc = Current;
        if (doc == null) return false;
        string? path = doc.FilePath;
        if (path == null || saveAs)
        {
            string suggested = path ?? NewGuidePath(doc.Guide);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = saveAs ? "Save guide as" : "Save guide",
                Filter = "Guides (*" + GuidePackage.Extension + ")|*" + GuidePackage.Extension,
                DefaultExt = GuidePackage.Extension,
                AddExtension = true,
                FileName = Path.GetFileName(suggested),
                InitialDirectory = ExistingFolder(Path.GetDirectoryName(suggested) ?? GuideFiles.GuidesFolder(_services)),
            };
            if (dialog.ShowDialog() != true) return false;
            path = dialog.FileName;
        }
        return await SaveToAsync(path!);
    }

    /// <summary>
    /// Writes the guide to <paramref name="path"/>. Redactions are burned into the step images and
    /// removed from the annotation lists, in the file and in the open guide, so a saved guide never
    /// holds the hidden pixels; other markup stays editable.
    /// </summary>
    public async Task<bool> SaveToAsync(string path)
    {
        var doc = Current;
        if (doc == null) return false;
        try
        {
            CommitLive?.Invoke();
            var (content, changed) = await Rendering.BurnAllAsync(doc);
            var guide = doc.CloneGuide();
            await Task.Run(() => GuideFiles.Write(path, guide, content));
            foreach (var id in changed) doc.SetContent(id, content.GetPng(id), content.GetAnnotationsJson(id));
            if (changed.Count > 0) StepsReplaced?.Invoke(changed);
            doc.FilePath = path;
            doc.MarkSaved();
            StateChanged?.Invoke(this, EventArgs.Empty);
            Log.Info("Guide saved (" + guide.Steps.Count + " steps, " + changed.Count + " with redactions burned in).");
            _ = AutosaveAsync();
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException)
        {
            Log.Error("Saving the guide failed (" + ex.GetType().Name + ").", null);
            _services.Toasts.ShowMessage("Could not save the guide", "The file could not be written. Choose another place with Save as.", ToastKind.Error);
            return false;
        }
    }

    // ------------------------------------------------------------------ autosave and recovery

    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        _autosave.Stop();
        _autosave.Start();
    }

    /// <summary>Keeps a working copy for crash recovery (redactions burned in, like a saved guide).</summary>
    public Task AutosaveAsync()
    {
        var doc = Current;
        if (doc == null) return Task.FromResult(0);
        _autosaving = AutosaveCoreAsync(doc, _autosaving);
        return _autosaving;
    }

    private async Task AutosaveCoreAsync(GuideDocument doc, Task previous)
    {
        try
        {
            await previous;
        }
        catch (Exception)
        {
            // The previous attempt already logged its failure.
        }
        if (!ReferenceEquals(doc, Current)) return;
        try
        {
            CommitLive?.Invoke();
            var (content, _) = await Rendering.BurnAllAsync(doc);
            var guide = doc.CloneGuide();
            string path = GuideFiles.AutosavePath(doc);
            string? origin = doc.FilePath;
            await Task.Run(() =>
            {
                GuideFiles.Write(path, guide, content);
                GuideFiles.WriteOrigin(path, origin);
            });
            // Closed while writing: the working copy must not outlive the guide.
            if (!ReferenceEquals(doc, Current)) GuideFiles.DeleteWorkingCopy(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException)
        {
            Log.Warn("Autosaving the guide failed (" + ex.GetType().Name + ").");
        }
    }

    /// <summary>Exit: writes the working copy now, on this thread, so the latest edits survive
    /// for recovery (the guide stays "open" until the user closes it).</summary>
    public void AutosaveNow()
    {
        var doc = Current;
        if (doc == null) return;
        _autosave.Stop();
        try
        {
            CommitLive?.Invoke();
            var (content, _) = Rendering.BurnAllAsync(doc, sync: true).GetAwaiter().GetResult();
            string path = GuideFiles.AutosavePath(doc);
            GuideFiles.Write(path, doc.CloneGuide(), content);
            GuideFiles.WriteOrigin(path, doc.FilePath);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException)
        {
            Log.Warn("Autosaving the guide at exit failed (" + ex.GetType().Name + ").");
        }
    }

    /// <summary>Working copies of guides that were open when the app last ended.</summary>
    public IReadOnlyList<string> Recoverable() => GuideFiles.Recoverable(Current?.Id);

    /// <summary>Opens a working copy as an unsaved guide (tied to its original file when it had
    /// one) and removes the old copy; the reopened guide autosaves under a new name.</summary>
    public async Task<bool> RecoverAsync(string autosavePath)
    {
        try
        {
            var (guide, content) = await Task.Run(() => GuideFiles.Read(autosavePath));
            string? origin = GuideFiles.ReadOrigin(autosavePath);
            var doc = GuideDocument.From(guide, content);
            doc.FilePath = origin;
            await OpenDocumentAsync(doc);
            GuideFiles.DeleteWorkingCopy(autosavePath);
            Log.Info("Guide recovered from its working copy.");
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException || ex is InvalidDataException)
        {
            Log.Warn("Recovering a guide failed (" + ex.GetType().Name + ").");
            _services.Toasts.ShowMessage("Could not recover the guide", "Its working copy could not be read.", ToastKind.Error);
            return false;
        }
    }

    public void DiscardRecoverable()
    {
        foreach (var f in Recoverable()) GuideFiles.DeleteWorkingCopy(f);
        Log.Info("Guide working copies discarded.");
    }

    // ------------------------------------------------------------------ export

    public static ExportPageSize RegionPageSize() =>
        RegionInfo.CurrentRegion.IsMetric ? ExportPageSize.A4 : ExportPageSize.Letter;

    public static string Extension(GuideExportFormat format) => format switch
    {
        GuideExportFormat.Word => ".docx",
        GuideExportFormat.PowerPoint => ".pptx",
        GuideExportFormat.WebPage => ".html",
        GuideExportFormat.Markdown => ".md",
        _ => "",
    };

    /// <summary>
    /// Exports with flattened images (redactions are final in the output). Word, PowerPoint and
    /// Web page write <paramref name="path"/>; Markdown writes guide.md and images/ into the
    /// folder <paramref name="path"/>; Clipboard puts RTF on the clipboard and ignores the path.
    /// Returns the file or folder written (null for the clipboard).
    /// </summary>
    public async Task<string?> ExportAsync(GuideExportFormat format, string? path)
    {
        var doc = Current ?? throw new InvalidOperationException("No guide is open.");
        CommitLive?.Invoke();
        var images = await Rendering.FlattenAllAsync(doc);
        var guide = doc.CloneGuide();
        var options = new ExportOptions { PageSize = RegionPageSize() };
        if (format == GuideExportFormat.Clipboard)
        {
            string rtf = await Task.Run(() => RtfExporter.ToRtf(guide, images, options));
            ClipboardService.SetRtf(rtf, PlainText(guide));
            Log.Info("Guide copied to the clipboard as rich text (" + guide.Steps.Count + " steps).");
            return null;
        }
        if (path == null) throw new ArgumentNullException(nameof(path));
        await Task.Run(() =>
        {
            if (format == GuideExportFormat.Markdown)
            {
                Directory.CreateDirectory(path);
                new MarkdownExporter().Export(guide, images, new DirectoryExportFolder(path), options);
                return;
            }
            IGuideExporter exporter = format switch
            {
                GuideExportFormat.Word => new DocxExporter(),
                GuideExportFormat.PowerPoint => new PptxExporter(),
                _ => new HtmlExporter(),
            };
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            try
            {
                using (var stream = File.Create(temp)) exporter.Export(guide, images, stream, options);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        });
        Log.Info("Guide exported as " + format + " (" + guide.Steps.Count + " steps).");
        return path;
    }

    /// <summary>Opens an exported file in its default app (setting Guides.OpenAfterExport).</summary>
    public void OpenExported(string path)
    {
        string target = Directory.Exists(path) ? Path.Combine(path, MarkdownExporter.DocumentName) : path;
        _services.Guard("Opening the exported guide", () => Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true }));
    }

    /// <summary>The guide as plain text, for apps that cannot paste rich text.</summary>
    internal static string PlainText(Guide guide)
    {
        var sb = new StringBuilder();
        sb.AppendLine(guide.Title.Trim().Length > 0 ? guide.Title.Trim() : ExportDocument.UntitledGuide).AppendLine();
        foreach (var s in guide.Steps)
        {
            int n = guide.NumberOf(s);
            sb.AppendLine((n > 0 ? n + ". " : "") + StepText.Plain(s.Title));
            if (s.Description.Trim().Length > 0) sb.AppendLine(StepText.Plain(s.Description));
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string ExistingFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return folder;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
    }

    // ------------------------------------------------------------------ sensitive data

    /// <summary>The always-hide terms: the guide's own plus the global list in settings.</summary>
    public IReadOnlyList<string> AlwaysHideTerms()
    {
        var list = new List<string>(Current?.Guide.AlwaysHide ?? new List<string>());
        foreach (var t in _services.Settings.Guides.AlwaysHideTerms())
            if (!list.Contains(t, StringComparer.OrdinalIgnoreCase)) list.Add(t);
        return list;
    }

    /// <summary>
    /// Recognises the text of every step image offline on a background thread and lists what looks
    /// sensitive. Text already under a redaction is left out. Throws <see cref="OcrException"/>
    /// when Windows has no text recognition.
    /// </summary>
    public async Task<List<SensitiveFinding>> FindSensitiveAsync(IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var doc = Current ?? throw new InvalidOperationException("No guide is open.");
        CommitLive?.Invoke();
        var terms = AlwaysHideTerms();
        var steps = doc.Guide.Steps.Where(s => !s.IsNote && doc.GetPng(s.Id) != null)
            .Select(s => (s.Id, Number: doc.Guide.NumberOf(s), Png: doc.GetPng(s.Id)!, Json: doc.GetAnnotationsJson(s.Id))).ToList();
        string language = _services.Settings.Ocr.Language;
        var found = await Task.Run(() =>
        {
            var list = new List<SensitiveFinding>();
            for (int i = 0; i < steps.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report((i, steps.Count));
                var (id, number, png, json) = steps[i];
                var image = GuideRendering.Decode(png);
                var outcome = WindowsOcr.Recognize(image, language, upscale: true);
                var words = outcome.Lines.SelectMany(l => l.Words).ToList();
                var hidden = Redactions(json);
                foreach (var match in SensitiveText.Find(words, terms))
                {
                    if (match.Boxes.All(b => hidden.Any(h => h.Contains(b)))) continue;
                    list.Add(new SensitiveFinding(id, number, match, Preview(image, match.Bounds)));
                }
            }
            progress?.Report((steps.Count, steps.Count));
            return list;
        }, cancel);
        doc.MarkChecked();
        Log.Info("Sensitive data check: " + found.Count + " matches in " + steps.Count + " steps.");
        return found;
    }

    private static List<RectI> Redactions(string? json)
    {
        var list = new List<RectI>();
        if (json == null) return list;
        try
        {
            foreach (var r in AnnotationSerializer.FromJson(json).Items.OfType<RedactAnnotation>())
                list.Add(RectI.FromLTRB((int)Math.Floor(r.Rect.X), (int)Math.Floor(r.Rect.Y), (int)Math.Ceiling(r.Rect.X + r.Rect.Width), (int)Math.Ceiling(r.Rect.Y + r.Rect.Height)));
        }
        catch (Exception ex) when (ex is FormatException || ex is Core.Json.JsonException)
        {
        }
        return list;
    }

    /// <summary>The match with a little of its surroundings, at most 240 × 40 pixels, frozen.</summary>
    private static BitmapSource? Preview(PixelBuffer image, RectI bounds)
    {
        var area = bounds.Inflate(8, 6).Intersect(new RectI(0, 0, image.Width, image.Height));
        if (area.IsEmpty) return null;
        var crop = image.Crop(area);
        double scale = Math.Min(1, Math.Min(240.0 / crop.Width, 40.0 / crop.Height));
        if (scale < 1) crop = ImageOps.ScaleBilinear(crop, Math.Max(1, (int)Math.Round(crop.Width * scale)), Math.Max(1, (int)Math.Round(crop.Height * scale)));
        var source = ImageCodec.ToBitmapSource(crop);
        if (source.CanFreeze) source.Freeze();
        return source;
    }

    /// <summary>
    /// Adds a solid redaction over every box of every selected finding, in every step; with
    /// <paramref name="replaceText"/>, also replaces the same texts in titles and descriptions
    /// (one undoable guide edit). The selected step gets its redactions through its editor, so
    /// Undo there removes them.
    /// </summary>
    public int HideSelected(IEnumerable<SensitiveFinding> findings, bool replaceText)
    {
        var doc = Current ?? throw new InvalidOperationException("No guide is open.");
        var selected = findings.Where(f => f.Selected).ToList();
        int added = 0;
        foreach (var group in selected.GroupBy(f => f.StepId))
        {
            var step = doc.Guide.Find(group.Key);
            if (step == null) continue;
            var rects = group.SelectMany(f => f.Match.Boxes).Distinct().ToList();
            var redactions = rects.Select(r => new RedactAnnotation
            {
                Rect = new RectD(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4),
                Mode = RedactMode.Solid,
                Color = 0xFF000000u,
            }).ToList();
            added += redactions.Count;
            var live = LiveSession?.Invoke(step.Id);
            if (live != null)
            {
                live.Controller.Stack.Execute(new CompositeCommand("Hide sensitive data", redactions.Select(r => (IDocumentCommand)new AddCommand(r))));
                continue;
            }
            var annotations = doc.GetAnnotations(step.Id) ?? new AnnotationDocument(StepSize(doc, step));
            foreach (var r in redactions) new AddCommand(r).Apply(annotations);
            doc.SetAnnotations(step.Id, AnnotationSerializer.ToJson(annotations));
        }
        if (replaceText)
        {
            var texts = selected.Select(f => f.Match.Text).Distinct().ToList();
            var edits = new List<IGuideCommand>();
            foreach (var s in doc.Guide.Steps)
            {
                string title = SensitiveText.ReplaceTexts(s.Title, texts), description = SensitiveText.ReplaceTexts(s.Description, texts);
                if (title == s.Title && description == s.Description) continue;
                edits.Add(new EditStepCommand(s.Id, x =>
                {
                    x.Title = title;
                    x.Description = description;
                }, "Hide sensitive text"));
            }
            if (edits.Count > 0) doc.Stack.Execute(new CompositeGuideCommand("Hide sensitive text", edits));
        }
        CommitLive?.Invoke();
        // Hiding what the check found is not a change the check has to look at again.
        doc.MarkChecked();
        Log.Info("Hid " + added + " sensitive areas" + (replaceText ? " and replaced their text." : "."));
        return added;
    }

    private static SizeI StepSize(GuideDocument doc, GuideStep step)
    {
        if (step.ImageWidth > 0 && step.ImageHeight > 0) return new SizeI(step.ImageWidth, step.ImageHeight);
        return PngInfo.TryGetSize(doc.GetPng(step.Id), out int w, out int h) ? new SizeI(w, h) : new SizeI(1, 1);
    }
}

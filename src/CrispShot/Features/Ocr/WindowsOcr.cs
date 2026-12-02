using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CrispShot.Core.Imaging;
using CrispShot.Core.Ocr;
using CrispShot.Platform;

namespace CrispShot.Features.Ocr;

/// <summary>An installed OCR language.</summary>
internal sealed class OcrLanguage
{
    public OcrLanguage(string tag, string displayName)
    {
        Tag = tag;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? tag : displayName;
    }

    public string Tag { get; }
    public string DisplayName { get; }

    public override string ToString() => DisplayName;
}

/// <summary>The recognised text. Never log <see cref="Text"/>.</summary>
internal sealed class OcrOutcome
{
    public OcrOutcome(string text, string languageTag, int lineCount, IReadOnlyList<OcrLanguage> languages)
    {
        Text = text;
        LanguageTag = languageTag;
        LineCount = lineCount;
        Languages = languages;
    }

    public string Text { get; }
    public string LanguageTag { get; }
    public int LineCount { get; }
    public IReadOnlyList<OcrLanguage> Languages { get; }

    /// <summary>The lines with their word boxes in pixels of the image passed in. Never log the text.</summary>
    public IReadOnlyList<OcrLineBox> Lines { get; internal set; } = new OcrLineBox[0];
}

internal enum OcrFailure { EngineUnavailable, NoLanguage, Failed }

/// <summary>A failure with a message fit for the user.</summary>
internal sealed class OcrException : Exception
{
    public OcrException(OcrFailure kind, string message, Exception? inner = null) : base(message, inner) => Kind = kind;

    public OcrFailure Kind { get; }
}

/// <summary>
/// Windows' built-in offline OCR (Windows.Media.Ocr), bound late through reflection so the exe has
/// no compile-time WinRT reference, needs no extra DLL and still builds on Linux (PLAN 5.8).
/// Every call blocks: run it on a thread-pool thread, never on the UI thread.
/// </summary>
internal static class WindowsOcr
{
    private const int Bgra8 = 87;          // Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8
    private const int Premultiplied = 0;   // BitmapAlphaMode.Premultiplied (screen pixels are opaque)
    private static readonly TimeSpan RecognizeTimeout = TimeSpan.FromSeconds(30);
    private static readonly object Gate = new object();
    private static Api? _api;
    private static string? _loadError;

    /// <summary>A clear reason when the engine cannot be loaded on this system, else null.</summary>
    public static string? UnavailableReason
    {
        get
        {
            Load();
            return _loadError;
        }
    }

    public static IReadOnlyList<OcrLanguage> GetLanguages()
    {
        var api = Load() ?? throw Unavailable();
        try
        {
            var list = (IEnumerable?)api.AvailableLanguages.GetValue(null) ?? Enumerable.Empty<object>();
            return list.Cast<object>().Select(api.Describe).ToList();
        }
        catch (Exception ex)
        {
            throw new OcrException(OcrFailure.EngineUnavailable, "Windows text recognition could not list its languages.", Unwrap(ex));
        }
    }

    /// <summary>The engine's largest accepted width or height (0 when unknown).</summary>
    public static int MaxImageDimension
    {
        get
        {
            var api = Load();
            try
            {
                return api == null ? 0 : Convert.ToInt32(api.MaxImageDimension.GetValue(null));
            }
            catch (Exception ex)
            {
                Log.Warn("OcrEngine.MaxImageDimension failed.", Unwrap(ex));
                return 0;
            }
        }
    }

    /// <summary>Recognises the image with the language <paramref name="languageTag"/> ("" = the
    /// user's profile languages, then the first installed one).</summary>
    public static OcrOutcome Recognize(PixelBuffer image, string? languageTag, bool upscale)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        var api = Load() ?? throw Unavailable();
        var languages = GetLanguages();
        if (languages.Count == 0)
            throw new OcrException(OcrFailure.NoLanguage,
                "Windows has no text recognition language installed. Add a language in Settings > Time & language > Language & region; its optional features include text recognition (OCR).");

        object engine = CreateEngine(api, languageTag, languages, out string usedTag);
        double scale = OcrScaling.ChooseScale(image.Width, image.Height, upscale, MaxImageDimension);
        var input = scale == 1 ? image : ImageOps.ScaleBilinear(image,
            Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));

        object? bitmap = null;
        try
        {
            object buffer = api.AsBuffer.Invoke(null, new object[] { input.Data })!;
            bitmap = api.CreateCopyFromBuffer.Invoke(null, new[]
            {
                buffer, Enum.ToObject(api.PixelFormatType, Bgra8), input.Width, input.Height, Enum.ToObject(api.AlphaModeType, Premultiplied),
            })!;
            object operation = api.RecognizeAsync.Invoke(engine, new[] { bitmap })!;
            var task = (Task)api.AsTask.Invoke(null, new[] { operation })!;
            if (!task.Wait(RecognizeTimeout)) throw new TimeoutException("Text recognition did not finish within " + RecognizeTimeout.TotalSeconds + " s.");
            object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
            var lines = ReadLines(api, result);
            string text = OcrTextAssembler.Assemble(lines);
            Log.Info("Text grab: " + lines.Count + " line(s), " + text.Length + " character(s), " + usedTag + ", scale " + scale.ToString("0.##") + ".");
            return new OcrOutcome(text, usedTag, lines.Count, languages) { Lines = scale == 1 ? lines : Unscale(lines, scale) };
        }
        catch (OcrException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var inner = Unwrap(ex);
            Log.Error("Text recognition failed.", inner);
            throw new OcrException(OcrFailure.Failed, "Text recognition failed: " + inner.Message, inner);
        }
        finally
        {
            (bitmap as IDisposable)?.Dispose();
        }
    }

    private static object CreateEngine(Api api, string? languageTag, IReadOnlyList<OcrLanguage> languages, out string usedTag)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(languageTag))
            {
                var engine = TryCreate(api, languageTag!);
                if (engine != null)
                {
                    usedTag = languageTag!;
                    return engine;
                }
                Log.Warn("OCR language " + languageTag + " is not installed; using the default.");
            }
            object? profile = api.TryCreateFromUserProfileLanguages.Invoke(null, null);
            if (profile != null)
            {
                object? language = api.RecognizerLanguage.GetValue(profile);
                usedTag = language != null ? api.Describe(language).Tag : languages[0].Tag;
                return profile;
            }
            foreach (var l in languages)
            {
                var engine = TryCreate(api, l.Tag);
                if (engine == null) continue;
                usedTag = l.Tag;
                return engine;
            }
        }
        catch (Exception ex)
        {
            throw new OcrException(OcrFailure.EngineUnavailable, "Windows text recognition could not start.", Unwrap(ex));
        }
        throw new OcrException(OcrFailure.NoLanguage, "None of the installed languages supports text recognition.");
    }

    private static object? TryCreate(Api api, string tag)
    {
        try
        {
            object language = Activator.CreateInstance(api.LanguageType, tag)!;
            return api.TryCreateFromLanguage.Invoke(null, new[] { language });
        }
        catch (Exception ex)
        {
            // An invalid tag in settings must not stop the default languages from working.
            Log.Warn("OCR language " + tag + " could not be used.", Unwrap(ex));
            return null;
        }
    }

    private static List<OcrLineBox> ReadLines(Api api, object result)
    {
        var lines = new List<OcrLineBox>();
        var rawLines = (IEnumerable?)api.Lines.GetValue(result) ?? Enumerable.Empty<object>();
        foreach (object line in rawLines)
        {
            var words = new List<OcrWordBox>();
            var rawWords = (IEnumerable?)api.Words.GetValue(line) ?? Enumerable.Empty<object>();
            foreach (object word in rawWords)
            {
                string text = (string?)api.WordText.GetValue(word) ?? "";
                object rect = api.BoundingRect.GetValue(word)!;
                var rt = rect.GetType();
                words.Add(new OcrWordBox(text,
                    Convert.ToDouble(rt.GetProperty("X")!.GetValue(rect)), Convert.ToDouble(rt.GetProperty("Y")!.GetValue(rect)),
                    Convert.ToDouble(rt.GetProperty("Width")!.GetValue(rect)), Convert.ToDouble(rt.GetProperty("Height")!.GetValue(rect))));
            }
            lines.Add(new OcrLineBox(words, (string?)api.LineText.GetValue(line) ?? ""));
        }
        return lines;
    }

    private static List<OcrLineBox> Unscale(List<OcrLineBox> lines, double scale) =>
        lines.Select(l => new OcrLineBox(l.Words.Select(w => new OcrWordBox(w.Text, w.X / scale, w.Y / scale, w.Width / scale, w.Height / scale)), l.Text)).ToList();

    private static OcrException Unavailable() =>
        new OcrException(OcrFailure.EngineUnavailable, "Windows text recognition is not available on this PC" + (_loadError != null ? ": " + _loadError : "."));

    private static Exception Unwrap(Exception ex)
    {
        while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null) ex = ex.InnerException;
        return ex;
    }

    private static Api? Load()
    {
        lock (Gate)
        {
            if (_api != null || _loadError != null) return _api;
            try
            {
                _api = new Api();
                Log.Info("Windows OCR bound.");
            }
            catch (Exception ex)
            {
                var inner = Unwrap(ex);
                _loadError = inner.Message;
                Log.Warn("Windows OCR is not available.", inner);
            }
            return _api;
        }
    }

    /// <summary>The reflected WinRT surface. The constructor throws when any piece is missing.</summary>
    private sealed class Api
    {
        public Api()
        {
            var engineType = WinRtType("Windows.Media.Ocr.OcrEngine");
            var resultType = WinRtType("Windows.Media.Ocr.OcrResult");
            var lineType = WinRtType("Windows.Media.Ocr.OcrLine");
            var wordType = WinRtType("Windows.Media.Ocr.OcrWord");
            LanguageType = WinRtType("Windows.Globalization.Language");
            var bitmapType = WinRtType("Windows.Graphics.Imaging.SoftwareBitmap");
            PixelFormatType = WinRtType("Windows.Graphics.Imaging.BitmapPixelFormat");
            AlphaModeType = WinRtType("Windows.Graphics.Imaging.BitmapAlphaMode");

            AvailableLanguages = Property(engineType, "AvailableRecognizerLanguages");
            MaxImageDimension = Property(engineType, "MaxImageDimension");
            RecognizerLanguage = Property(engineType, "RecognizerLanguage");
            TryCreateFromLanguage = Method(engineType, "TryCreateFromLanguage", 1);
            TryCreateFromUserProfileLanguages = Method(engineType, "TryCreateFromUserProfileLanguages", 0);
            RecognizeAsync = Method(engineType, "RecognizeAsync", 1);
            Lines = Property(resultType, "Lines");
            Words = Property(lineType, "Words");
            LineText = Property(lineType, "Text");
            WordText = Property(wordType, "Text");
            BoundingRect = Property(wordType, "BoundingRect");
            LanguageTag = Property(LanguageType, "LanguageTag");
            DisplayName = Property(LanguageType, "DisplayName");
            CreateCopyFromBuffer = Method(bitmapType, "CreateCopyFromBuffer", 5);

            // In-box with .NET Framework 4.5+: the WinRT interop helpers (IBuffer, IAsyncOperation).
            var interop = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            var bufferExtensions = interop.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions", throwOnError: true)!;
            AsBuffer = bufferExtensions.GetMethod("AsBuffer", new[] { typeof(byte[]) })
                       ?? throw new MissingMethodException("WindowsRuntimeBufferExtensions.AsBuffer(byte[])");
            var systemExtensions = interop.GetType("System.WindowsRuntimeSystemExtensions", throwOnError: true)!;
            var asTask = systemExtensions.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m =>
                m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType.IsGenericType &&
                m.GetParameters()[0].ParameterType.GetGenericTypeDefinition().Name == "IAsyncOperation`1")
                ?? throw new MissingMethodException("WindowsRuntimeSystemExtensions.AsTask(IAsyncOperation<T>)");
            AsTask = asTask.MakeGenericMethod(resultType);
        }

        public Type LanguageType { get; }
        public Type PixelFormatType { get; }
        public Type AlphaModeType { get; }
        public PropertyInfo AvailableLanguages { get; }
        public PropertyInfo MaxImageDimension { get; }
        public PropertyInfo RecognizerLanguage { get; }
        public MethodInfo TryCreateFromLanguage { get; }
        public MethodInfo TryCreateFromUserProfileLanguages { get; }
        public MethodInfo RecognizeAsync { get; }
        public PropertyInfo Lines { get; }
        public PropertyInfo Words { get; }
        public PropertyInfo LineText { get; }
        public PropertyInfo WordText { get; }
        public PropertyInfo BoundingRect { get; }
        public PropertyInfo LanguageTag { get; }
        public PropertyInfo DisplayName { get; }
        public MethodInfo CreateCopyFromBuffer { get; }
        public MethodInfo AsBuffer { get; }
        public MethodInfo AsTask { get; }

        public OcrLanguage Describe(object language) =>
            new OcrLanguage((string?)LanguageTag.GetValue(language) ?? "", (string?)DisplayName.GetValue(language) ?? "");

        // WinRT types resolve by namespace through the WinRT binder; the assembly part of the name
        // differs between documentation and Windows versions, so try the known spellings.
        private static Type WinRtType(string fullName)
        {
            Exception? last = null;
            foreach (var assembly in new[] { "Windows.Foundation", "Windows", "Windows.Foundation.UniversalApiContract" })
            {
                try
                {
                    var type = Type.GetType(fullName + ", " + assembly + ", ContentType=WindowsRuntime", throwOnError: false);
                    if (type != null) return type;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw new TypeLoadException("The Windows Runtime type " + fullName + " could not be loaded.", last!);
        }

        private static PropertyInfo Property(Type type, string name) =>
            type.GetProperty(name) ?? throw new MissingMemberException(type.FullName, name);

        private static MethodInfo Method(Type type, string name, int parameters) =>
            type.GetMethods().FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
            ?? throw new MissingMethodException(type.FullName, name);
    }
}

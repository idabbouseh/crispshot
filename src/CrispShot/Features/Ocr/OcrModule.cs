using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Ocr;

/// <summary>Text grab (PLAN 5.8): the Ocr selection mode and the "tools.ocr" action.</summary>
public sealed class OcrModule : IFeatureModule
{
    private AppServices _services = null!;
    private OcrResultWindow? _window;

    public string Name => "Ocr";

    public void Initialize(AppServices services) => _services = services;

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.GrabText, "Grab text", Glyphs.Text, ActionGroups.Tools, 10,
            () => _services.Capture.StartSelection(SelectionMode.Ocr)),
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[] { new OcrHandler(this) };

    /// <summary>Recognises on a thread-pool thread; the continuation runs on the UI thread.</summary>
    internal static void RecognizeAsync(AppServices services, PixelBuffer image, string? language, Action<OcrOutcome?, OcrException?> done)
    {
        bool upscale = services.Settings.Ocr.Upscale;
        Task.Run(() => WindowsOcr.Recognize(image, language, upscale)).ContinueWith(t => services.RunOnUi(() =>
        {
            if (t.Status == TaskStatus.RanToCompletion)
            {
                done(t.Result, null);
                return;
            }
            var error = t.Exception?.GetBaseException();
            if (!(error is OcrException ocr))
            {
                Log.Error("Text grab failed.", error);
                ocr = new OcrException(OcrFailure.Failed, "Text recognition failed: " + (error?.Message ?? "unknown error"), error);
            }
            done(null, ocr);
        }));
    }

    private void Start(SelectionResult selection)
    {
        _window?.Close();
        _window = null;
        var image = selection.CropImage();
        var rect = selection.Rect;
        var busy = _services.Capture.EnterBusy("text grab");
        RecognizeAsync(_services, image, _services.Settings.Ocr.Language, (outcome, error) =>
        {
            busy.Dispose();
            if (outcome == null)
            {
                ShowFailure(error!);
                return;
            }
            Show(outcome, image, rect);
        });
    }

    private void Show(OcrOutcome outcome, PixelBuffer image, RectI rect)
    {
        bool copied = false;
        if (outcome.Text.Length > 0 && _services.Settings.Ocr.AutoCopy)
            copied = ErrorGuard.Run("Copying the text", () => ClipboardService.SetText(outcome.Text));
        var window = new OcrResultWindow();
        window.SetText(outcome.Text, StatusFor(outcome, copied));
        window.SetLanguages(outcome.Languages, outcome.LanguageTag);
        window.LanguageChosen += tag => Rerun(window, image, tag);
        window.Closed += (_, _) =>
        {
            if (_window == window) _window = null;
        };
        _window = window;
        window.ShowNear(rect);
    }

    private void Rerun(OcrResultWindow window, PixelBuffer image, string tag)
    {
        window.SetBusy("Recognising…");
        _services.Store.Update(s => s.Ocr.Language = tag);
        RecognizeAsync(_services, image, tag, (outcome, error) =>
        {
            if (!window.IsVisible) return;
            if (outcome == null) window.SetText(window.Text, error!.Message);
            else window.SetText(outcome.Text, StatusFor(outcome, copied: false));
        });
    }

    private static string StatusFor(OcrOutcome outcome, bool copied)
    {
        if (outcome.Text.Length == 0) return "No text was found in the selection.";
        string lines = outcome.LineCount == 1 ? "1 line" : outcome.LineCount + " lines";
        return copied ? lines + ", copied to the clipboard." : lines + ". Edit the text, then copy it.";
    }

    private void ShowFailure(OcrException error)
    {
        switch (error.Kind)
        {
            case OcrFailure.NoLanguage:
                _services.Toasts.ShowMessage("Text grab needs a language", error.Message, ToastKind.Warning);
                break;
            case OcrFailure.EngineUnavailable:
                _services.Toasts.ShowMessage("Text grab is not available", error.Message, ToastKind.Error);
                break;
            default:
                _services.Toasts.ShowMessage("Text grab did not work", error.Message, ToastKind.Error);
                break;
        }
    }

    private sealed class OcrHandler : ISelectionHandler
    {
        private readonly OcrModule _module;

        public OcrHandler(OcrModule module) => _module = module;

        public SelectionMode Mode => SelectionMode.Ocr;

        public void Handle(SelectionResult selection) => _module.Start(selection);
    }
}

using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Editor;

/// <summary>WP3: the annotation editor, plus "Edit clipboard image" and "Open image in editor".</summary>
public sealed class EditorModule : IFeatureModule
{
    private AppServices _services = null!;
    private EditorService? _editor;

    public string Name => "Editor";

    public void Initialize(AppServices services)
    {
        _services = services;
        _editor = new EditorService(services);
        services.Editor = _editor;
    }

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.EditClipboard, "Edit clipboard image", Glyphs.Paste, ActionGroups.Tools, 30, EditClipboard),
        new AppAction(ActionIds.OpenImage, "Open image in editor", Glyphs.OpenFile, ActionGroups.Tools, 40, OpenImage),
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();

    private void EditClipboard()
    {
        var image = ClipboardService.GetImage();
        if (image == null)
        {
            _services.Toasts.ShowMessage("No image on the clipboard", "Copy an image first, then try again.", ToastKind.Info);
            return;
        }
        // Not from the screen: the editor opens on the monitor under the cursor.
        _services.Editor.Open(new CaptureResult(image, CaptureKind.Region, RectI.Empty));
    }

    private void OpenImage()
    {
        string folder = Paths.ResolveCaptureFolder(_services.Settings.Capture);
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open image in editor",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
            CheckFileExists = true,
            Multiselect = true,
        };
        try
        {
            if (System.IO.Directory.Exists(folder)) dialog.InitialDirectory = folder;
        }
        catch (ArgumentException)
        {
        }
        if (dialog.ShowDialog() != true) return;
        foreach (var file in dialog.FileNames) _services.Editor.OpenFile(file);
    }
}

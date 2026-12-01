using System.Collections.Generic;
using CrispShot.Features.Editor;
using CrispShot.Features.Home;
using CrispShot.Features.Ocr;
using CrispShot.Features.Overlay;
using CrispShot.Features.Pin;
using CrispShot.Features.Recording;
using CrispShot.Features.Scrolling;
using CrispShot.Features.Settings;
using CrispShot.Features.Toast;

namespace CrispShot.Shell;

/// <summary>Every feature module, listed once, in initialisation order.</summary>
public static class FeatureCatalog
{
    public static IReadOnlyList<IFeatureModule> CreateAll() => new IFeatureModule[]
    {
        new OverlayModule(),
        new ToastModule(),
        new PinModule(),
        new EditorModule(),
        new RecordingModule(),
        new ScrollingModule(),
        new OcrModule(),
        new SettingsModule(),
        new HomeModule(),
    };
}

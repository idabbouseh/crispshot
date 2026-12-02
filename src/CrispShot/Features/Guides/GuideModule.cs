using System;
using System.Collections.Generic;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// The Guide Builder's recording side: guide.start ("New guide", the start panel; Finish while
/// recording) and guide.step ("Add guide step", which starts a guide with the default settings
/// when none is running). Finished guides go to <see cref="AppServices.GuideWorkspace"/>.
/// </summary>
public sealed class GuideModule : IFeatureModule, IDisposable
{
    public const string StepHotkey = "Ctrl+Alt+PrintScreen";

    private GuideController? _controller;

    public string Name => "Guide";

    public void Initialize(AppServices services)
    {
        _controller = new GuideController(services);
        GuideController.Current = _controller;
    }

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.GuideStart, "New guide", Glyphs.Document, ActionGroups.Tools, 15, () => _controller?.StartOrFinish())
        {
            Description = "Record a task step by step and get an editable how-to guide.",
            TitleProvider = () => _controller?.TrayTitle,
        },
        // Not in the sidebar (group App): from the main window it would capture the window itself.
        new AppAction(ActionIds.GuideStep, "Add guide step", Glyphs.Camera, ActionGroups.App, 20, () => _controller?.StepNow())
        {
            DefaultHotkey = StepHotkey,
            Description = "Adds a step to the guide being recorded, or starts a new guide with the first step.",
            ShowInTray = false,
        },
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[0];

    public void Dispose()
    {
        _controller?.Dispose();
        if (GuideController.Current == _controller) GuideController.Current = null;
    }
}

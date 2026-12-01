using System.Collections.Generic;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Recording;

/// <summary>
/// Screen recording (PLAN 5.6): the Record selection mode and a tools.record action that toggles
/// (select a region when idle, stop while recording). Stop also comes from the control bar and
/// the tray icon; Esc deliberately does not stop, the recorded app may need it.
/// </summary>
public sealed class RecordingModule : IFeatureModule
{
    private RecordingController? _controller;

    public string Name => "Recording";

    public void Initialize(AppServices services)
    {
        _controller = new RecordingController(services);
        RecordingController.Current = _controller;
    }

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.Record, "Record screen", Glyphs.Record, ActionGroups.Tools, 0, () => _controller?.Toggle())
        {
            TitleProvider = () => _controller?.TrayTitle,
        },
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[] { new RecordHandler(this) };

    private sealed class RecordHandler : ISelectionHandler
    {
        private readonly RecordingModule _module;

        public RecordHandler(RecordingModule module) => _module = module;

        public SelectionMode Mode => SelectionMode.Record;

        public void Handle(SelectionResult selection) => _module._controller?.Start(selection.Rect);
    }
}

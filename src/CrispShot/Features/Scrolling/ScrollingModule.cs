using System;
using System.Collections.Generic;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Scrolling;

/// <summary>Scrolling capture (PLAN 5.7): the Scroll selection mode and the "capture.scroll" action.</summary>
public sealed class ScrollingModule : IFeatureModule
{
    private AppServices _services = null!;

    public string Name => "Scrolling";

    public void Initialize(AppServices services) => _services = services;

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.CaptureScroll, "Scrolling capture", Glyphs.Scroll, ActionGroups.Capture, 40,
            () => _services.Capture.StartSelection(SelectionMode.Scroll)),
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[] { new ScrollHandler(this) };

    private sealed class ScrollHandler : ISelectionHandler
    {
        private readonly ScrollingModule _module;

        public ScrollHandler(ScrollingModule module) => _module = module;

        public SelectionMode Mode => SelectionMode.Scroll;

        public void Handle(SelectionResult selection)
        {
            var services = _module._services;
            var region = selection.Rect;
            if (region.Width < 16 || region.Height < 64)
            {
                services.Toasts.ShowMessage("Scrolling capture", "Select a taller area to scroll through.", ToastKind.Warning);
                return;
            }
            var target = selection.Window?.Handle ?? IntPtr.Zero;
            var driver = ScrollDrivers.Create(services.Settings.Scrolling, region, target);
            Log.Info("Scrolling capture of " + region.Width + "x" + region.Height + " with " + services.Settings.Scrolling.Method + ".");
            ScrollingFlow.Start(services, region, driver, outcome => Finish(services, region, outcome));
        }

        private static void Finish(AppServices services, Core.Geometry.RectI region, ScrollCaptureOutcome outcome)
        {
            if (outcome.Image != null)
                services.Capture.Complete(new CaptureResult(outcome.Image, CaptureKind.Scrolling, region));
            if (outcome.Image == null)
                services.Toasts.ShowMessage("Scrolling capture failed", outcome.Explanation, ToastKind.Error);
            else if (outcome.StoppedEarly)
                services.Toasts.ShowMessage("Scrolling capture stopped early", outcome.Explanation, ToastKind.Warning);
        }
    }
}

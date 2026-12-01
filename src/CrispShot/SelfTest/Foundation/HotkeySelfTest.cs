using System;
using System.Linq;
using CrispShot.Core.Hotkeys;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

internal sealed class HotkeySelfTest : ISelfTest
{
    public string Name => "Foundation.Hotkeys";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        foreach (var action in services.Actions.Where(a => a.AllowHotkey))
        {
            var gesture = services.GetHotkey(action.Id);
            ctx.Note(action.Id + ": " + (gesture?.ToDisplayString() ?? "unassigned") + " -> " + services.GetHotkeyStatus(action.Id));
        }
        ctx.Check(services.GetHotkeyStatus("capture.region") != HotkeyStatus.Unassigned, "the default region hotkey is assigned");

        using var manager = new HotkeyManager();
        var gestureA = HotkeyGesture.Parse("Ctrl+Alt+Shift+F24");
        int fired = 0;
        ctx.Require(manager.Register("test.a", gestureA, () => fired++), "an unusual hotkey registers");
        ctx.Check(manager.GetStatus("test.a") == HotkeyStatus.Registered, "status is Registered");

        // Simulate the key press by posting the WM_HOTKEY Windows would send.
        User32.PostMessage(manager.WindowHandle, NativeConstants.WM_HOTKEY, new IntPtr(1), IntPtr.Zero);
        ctx.WaitUntil(() => fired > 0, TimeSpan.FromSeconds(2));
        ctx.Check(fired == 1, "WM_HOTKEY runs the callback");

        ctx.Check(!manager.Register("test.b", gestureA, () => { }), "the same combination cannot be registered twice");
        ctx.Check(manager.GetStatus("test.b") == HotkeyStatus.Conflict, "a refused combination is reported as Conflict");
        ctx.Check(manager.GetLastError("test.b") == NativeConstants.ERROR_HOTKEY_ALREADY_REGISTERED, "the refusal is error 1409");

        manager.Suspend();
        ctx.Check(manager.Register("test.b", gestureA, () => { }), "while suspended the combination is free");
        manager.Unregister("test.a");
        manager.Resume();
        ctx.Check(manager.GetStatus("test.b") == HotkeyStatus.Registered, "resume registers the rebound hotkey");

        manager.Register("test.b", HotkeyGesture.Parse("Ctrl+Alt+Shift+F23"), () => { });
        ctx.Check(manager.GetGesture("test.b")!.VirtualKey == 0x86, "rebinding at runtime replaces the gesture");
        manager.Unregister("test.b");
        ctx.Check(manager.GetStatus("test.b") == HotkeyStatus.Unassigned, "unregister clears the status");

        // Suspend is reference-counted: hotkeys come back with the last Resume only.
        manager.Register("test.c", gestureA, () => { });
        manager.Suspend();
        manager.Suspend();
        manager.Resume();
        ctx.Check(manager.IsSuspended, "after two Suspends and one Resume the hotkeys stay suspended");
        using (var probe = new HotkeyManager())
            ctx.Check(probe.Register("probe", gestureA, () => { }), "while suspended another registration can take the combination");
        manager.Resume();
        ctx.Check(!manager.IsSuspended && manager.GetStatus("test.c") == HotkeyStatus.Registered, "the last Resume registers again");
        manager.Resume();
        ctx.Check(!manager.IsSuspended, "an extra Resume is ignored");
        manager.Unregister("test.c");

        // Temporary registrations are invisible to the settings sync and released on Dispose.
        var temp = manager.RegisterTemporary("test.temp", HotkeyGesture.Parse("Ctrl+Alt+Shift+F21"), () => { });
        ctx.Check(temp.IsRegistered && manager.GetStatus("test.temp") == HotkeyStatus.Registered, "a temporary hotkey registers");
        ctx.Check(!manager.RegisteredActionIds.Contains("test.temp"), "temporary hotkeys are not listed as action hotkeys");
        temp.Dispose();
        ctx.Check(manager.GetStatus("test.temp") == HotkeyStatus.Unassigned, "disposing releases a temporary hotkey");

        // Rebinding through AppServices persists to settings and re-registers.
        var original = services.GetHotkey("capture.fullscreen");
        try
        {
            var status = services.SetHotkey("capture.fullscreen", HotkeyGesture.Parse("Ctrl+Alt+Shift+F22"));
            ctx.Check(services.Settings.Hotkeys.Bindings.TryGetValue("capture.fullscreen", out var saved) && saved == "Ctrl+Alt+Shift+F22",
                "SetHotkey stores the binding in settings");
            ctx.Check(status == HotkeyStatus.Registered, "SetHotkey registers the new combination");
            services.SetHotkey("capture.fullscreen", null);
            ctx.Check(services.GetHotkeyStatus("capture.fullscreen") == HotkeyStatus.Unassigned, "clearing a hotkey unregisters it");
        }
        finally
        {
            services.SetHotkey("capture.fullscreen", original);
            if (original != null) services.Settings.Hotkeys.Bindings.Remove("capture.fullscreen");
            services.Store.Save();
        }
    }
}

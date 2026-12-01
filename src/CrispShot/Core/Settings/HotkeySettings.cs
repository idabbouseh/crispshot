using System.Collections.Generic;

namespace CrispShot.Core.Settings;

/// <summary>Hotkey overrides by action id. An action that is absent uses its default hotkey; an
/// empty string means the user cleared it (unassigned).</summary>
[SettingsSection("Hotkeys", "\uE765", 2)]
public sealed class HotkeySettings
{
    [Setting("Hotkeys", Kind = SettingKind.Hidden)]
    public Dictionary<string, string> Bindings { get; set; } = new Dictionary<string, string>();

    /// <summary>The gesture text for the action: the override when present, else the default.</summary>
    public string Resolve(string actionId, string defaultGesture) =>
        Bindings.TryGetValue(actionId, out var value) && value != null ? value : defaultGesture;
}

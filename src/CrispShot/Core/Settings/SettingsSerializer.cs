using System;
using CrispShot.Core.Json;

namespace CrispShot.Core.Settings;

public static class SettingsSerializer
{
    public static string ToJson(AppSettings settings)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        return JsonText.Serialize(JsonMapper.ToJsonValue(settings), indented: true);
    }

    /// <summary>Never throws: invalid JSON gives defaults, missing members keep defaults, unknown
    /// members are ignored and ranged numbers are clamped.</summary>
    public static AppSettings FromJson(string? json)
    {
        TryFromJson(json, out var settings, out _);
        return settings;
    }

    /// <summary>Like <see cref="FromJson"/> but reports whether the text was valid JSON, so the
    /// caller can keep a copy of a corrupt file before it is overwritten.</summary>
    public static bool TryFromJson(string? json, out AppSettings settings, out string? error)
    {
        settings = new AppSettings();
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "The settings text is empty.";
            return false;
        }
        object? root;
        try
        {
            root = JsonText.Parse(json!);
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
        if (root is not JsonObject obj)
        {
            error = "The settings text is not a JSON object.";
            return false;
        }
        JsonMapper.Populate(settings, obj);
        SettingsSchema.Normalize(settings);
        return true;
    }
}

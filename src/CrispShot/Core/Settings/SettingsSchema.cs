using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CrispShot.Core.Json;

namespace CrispShot.Core.Settings;

/// <summary>One property marked with <see cref="SettingAttribute"/>.</summary>
public sealed class SettingInfo
{
    internal SettingInfo(PropertyInfo property, SettingAttribute attribute)
    {
        Property = property;
        Attribute = attribute;
        Kind = ResolveKind(property.PropertyType, attribute);
    }

    public PropertyInfo Property { get; }
    public SettingAttribute Attribute { get; }
    /// <summary>The effective kind (never <see cref="SettingKind.Auto"/>).</summary>
    public SettingKind Kind { get; }
    public string Name => Property.Name;

    public object? GetValue(object section) => Property.GetValue(section, null);
    public void SetValue(object section, object? value) => Property.SetValue(section, value, null);

    private static SettingKind ResolveKind(Type type, SettingAttribute a)
    {
        if (a.Kind != SettingKind.Auto) return a.Kind;
        if (type == typeof(bool)) return SettingKind.Toggle;
        if (type.IsEnum) return SettingKind.Choice;
        if (type == typeof(string)) return SettingKind.Text;
        if (type == typeof(int) || type == typeof(double) || type == typeof(long) || type == typeof(float))
            return a.HasRange ? SettingKind.Slider : SettingKind.Number;
        return SettingKind.Hidden;
    }
}

/// <summary>One property of <see cref="AppSettings"/> whose type has <see cref="SettingsSectionAttribute"/>.</summary>
public sealed class SettingsSectionInfo
{
    internal SettingsSectionInfo(PropertyInfo property, SettingsSectionAttribute attribute, IReadOnlyList<SettingInfo> settings)
    {
        Property = property;
        Attribute = attribute;
        Settings = settings;
    }

    /// <summary>The property on AppSettings, for example AppSettings.Capture.</summary>
    public PropertyInfo Property { get; }
    public SettingsSectionAttribute Attribute { get; }
    /// <summary>All settings, ordered, including hidden ones.</summary>
    public IReadOnlyList<SettingInfo> Settings { get; }
    public string Name => Property.Name;
    public Type SectionType => Property.PropertyType;

    public object GetSection(AppSettings settings) => Property.GetValue(settings, null)!;

    /// <summary>Replaces the section with a fresh default instance.</summary>
    public void Reset(AppSettings settings) => Property.SetValue(settings, Activator.CreateInstance(SectionType), null);
}

/// <summary>Reflection view of the settings metadata, used by the settings window and to clamp values.</summary>
public static class SettingsSchema
{
    private static IReadOnlyList<SettingsSectionInfo>? _sections;

    public static IReadOnlyList<SettingsSectionInfo> Sections => _sections ??= Build();

    public static SettingsSectionInfo? FindSection(string name) =>
        Sections.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Clamps every ranged number into [Min, Max] and replaces null sections or strings
    /// with defaults, so code reading settings never has to re-validate.</summary>
    public static void Normalize(AppSettings settings)
    {
        foreach (var section in Sections)
        {
            var value = section.Property.GetValue(settings, null);
            if (value == null)
            {
                section.Reset(settings);
                continue;
            }
            var defaults = Activator.CreateInstance(section.SectionType)!;
            foreach (var s in section.Settings)
            {
                var type = s.Property.PropertyType;
                if (type == typeof(string) && s.GetValue(value) == null)
                    s.SetValue(value, s.GetValue(defaults));
                if (!s.Attribute.HasRange) continue;
                if (type == typeof(int))
                {
                    int v = (int)s.GetValue(value)!;
                    s.SetValue(value, (int)Math.Max(s.Attribute.Min, Math.Min(s.Attribute.Max, v)));
                }
                else if (type == typeof(double))
                {
                    double v = (double)s.GetValue(value)!;
                    s.SetValue(value, Math.Max(s.Attribute.Min, Math.Min(s.Attribute.Max, v)));
                }
            }
            // Collections replaced by null in a hand-edited file come back as their defaults.
            foreach (var p in JsonMapper.MappedProperties(section.SectionType))
            {
                if (!p.PropertyType.IsValueType && p.GetValue(value, null) == null)
                    p.SetValue(value, p.GetValue(defaults, null), null);
            }
        }
    }

    private static IReadOnlyList<SettingsSectionInfo> Build()
    {
        var list = new List<SettingsSectionInfo>();
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var sectionAttr = p.PropertyType.GetCustomAttribute<SettingsSectionAttribute>();
            if (sectionAttr == null) continue;
            var settings = p.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(sp => new { sp, attr = sp.GetCustomAttribute<SettingAttribute>() })
                .Where(x => x.attr != null && x.sp.CanRead && x.sp.CanWrite)
                .OrderBy(x => x.attr!.Order)
                .Select(x => new SettingInfo(x.sp, x.attr!))
                .ToList();
            list.Add(new SettingsSectionInfo(p, sectionAttr, settings));
        }
        return list.OrderBy(s => s.Attribute.Order).ToList();
    }
}

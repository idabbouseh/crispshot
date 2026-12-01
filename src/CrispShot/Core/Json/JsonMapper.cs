using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace CrispShot.Core.Json;

/// <summary>Marks a public property that <see cref="JsonMapper"/> must not read or write.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class JsonIgnoreAttribute : Attribute { }

/// <summary>
/// Reflection mapper between plain objects and the <see cref="JsonText"/> value model. Public
/// read/write instance properties are mapped by name; enums are written as their names.
/// Reading never throws on content: unknown members are ignored, and a member whose JSON value
/// has the wrong type keeps the value the target already had (its default).
/// </summary>
public static class JsonMapper
{
    public static object? ToJsonValue(object? value)
    {
        switch (value)
        {
            case null: return null;
            case string or bool: return value;
            case Enum e: return e.ToString();
            case int or long or short or byte or uint or ushort or sbyte: return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            case double or float or decimal: return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            case JsonObject: return value;
            case IDictionary dict:
            {
                var obj = new JsonObject();
                foreach (DictionaryEntry entry in dict)
                    obj.Set(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "", ToJsonValue(entry.Value));
                return obj;
            }
            case IEnumerable list:
            {
                var items = new List<object?>();
                foreach (var item in list) items.Add(ToJsonValue(item));
                return items;
            }
            default:
            {
                var obj = new JsonObject();
                foreach (var p in MappedProperties(value.GetType()))
                    obj.Set(p.Name, ToJsonValue(p.GetValue(value, null)));
                return obj;
            }
        }
    }

    /// <summary>Copies matching members of <paramref name="json"/> into <paramref name="target"/>.</summary>
    public static void Populate(object target, JsonObject json)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (json == null) throw new ArgumentNullException(nameof(json));
        foreach (var p in MappedProperties(target.GetType()))
        {
            if (!json.TryGetValue(p.Name, out var raw)) continue;
            var current = p.GetValue(target, null);
            if (TryConvert(raw, p.PropertyType, current, out var converted))
                p.SetValue(target, converted, null);
        }
    }

    public static T FromJsonValue<T>(object? json) where T : class, new()
    {
        var target = new T();
        if (json is JsonObject obj) Populate(target, obj);
        return target;
    }

    public static IEnumerable<PropertyInfo> MappedProperties(Type type)
    {
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length != 0) continue;
            if (p.GetSetMethod() == null || p.IsDefined(typeof(JsonIgnoreAttribute), true)) continue;
            yield return p;
        }
    }

    /// <summary>Converts a JSON value to <paramref name="type"/>. <paramref name="existing"/> is
    /// reused for nested objects and dictionaries so initialisers (comparers, defaults) survive.</summary>
    public static bool TryConvert(object? json, Type type, object? existing, out object? result)
    {
        result = null;
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying != null)
        {
            if (json == null) return true;
            return TryConvert(json, underlying, null, out result);
        }
        if (json == null) return false;

        if (type == typeof(string))
        {
            if (json is string s) { result = s; return true; }
            return false;
        }
        if (type == typeof(bool))
        {
            if (json is bool b) { result = b; return true; }
            return false;
        }
        if (type.IsEnum) return TryConvertEnum(json, type, out result);
        if (IsNumeric(type)) return TryConvertNumber(json, type, out result);

        if (json is JsonObject obj)
        {
            var dictInterface = FindGenericInterface(type, typeof(IDictionary<,>));
            if (dictInterface != null)
            {
                var args = dictInterface.GetGenericArguments();
                if (args[0] != typeof(string)) return false;
                var dict = existing as IDictionary ?? CreateInstance(type) as IDictionary;
                if (dict == null) return false;
                dict.Clear();
                foreach (var member in obj)
                {
                    if (TryConvert(member.Value, args[1], null, out var item)) dict[member.Key] = item;
                }
                result = dict;
                return true;
            }
            if (type.IsClass && !typeof(IEnumerable).IsAssignableFrom(type))
            {
                var target = existing ?? CreateInstance(type);
                if (target == null) return false;
                Populate(target, obj);
                result = target;
                return true;
            }
            return false;
        }

        if (json is List<object?> array)
        {
            Type? elementType = type.IsArray ? type.GetElementType() : FindGenericInterface(type, typeof(IList<>))?.GetGenericArguments()[0];
            if (elementType == null) return false;
            var items = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
            foreach (var raw in array)
            {
                if (TryConvert(raw, elementType, null, out var item)) items.Add(item);
            }
            if (type.IsArray)
            {
                var arr = Array.CreateInstance(elementType, items.Count);
                items.CopyTo(arr, 0);
                result = arr;
                return true;
            }
            if (type.IsAssignableFrom(items.GetType())) { result = items; return true; }
            var list = CreateInstance(type) as IList;
            if (list == null) return false;
            foreach (var item in items) list.Add(item);
            result = list;
            return true;
        }
        return false;
    }

    private static bool TryConvertEnum(object json, Type type, out object? result)
    {
        result = null;
        if (json is string s)
        {
            foreach (var name in Enum.GetNames(type))
            {
                if (string.Equals(name, s.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    result = Enum.Parse(type, name);
                    return true;
                }
            }
            return false;
        }
        if (json is long l)
        {
            var value = Enum.ToObject(type, l);
            if (!Enum.IsDefined(type, value)) return false;
            result = value;
            return true;
        }
        return false;
    }

    private static bool TryConvertNumber(object json, Type type, out object? result)
    {
        result = null;
        double d;
        if (json is long l) d = l;
        else if (json is double dd) d = dd;
        else return false;
        if (double.IsNaN(d) || double.IsInfinity(d)) return false;
        try
        {
            if (type == typeof(double)) result = d;
            else if (type == typeof(float)) result = (float)d;
            else if (type == typeof(decimal)) result = (decimal)d;
            else result = Convert.ChangeType(Math.Round(d), type, CultureInfo.InvariantCulture);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool IsNumeric(Type t) =>
        t == typeof(int) || t == typeof(long) || t == typeof(double) || t == typeof(float) || t == typeof(decimal) ||
        t == typeof(short) || t == typeof(byte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(sbyte);

    private static Type? FindGenericInterface(Type type, Type genericDefinition)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == genericDefinition) return type;
        foreach (var i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == genericDefinition) return i;
        }
        return null;
    }

    private static object? CreateInstance(Type type)
    {
        if (type.IsAbstract || type.IsInterface) return null;
        if (type.GetConstructor(Type.EmptyTypes) == null) return null;
        return Activator.CreateInstance(type);
    }
}

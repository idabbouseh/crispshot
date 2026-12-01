using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CrispShot.Core.Json;

public sealed class JsonException : Exception
{
    public JsonException(string message, int position) : base(message + " (at character " + position + ")")
    {
        Position = position;
    }

    public int Position { get; }
}

/// <summary>
/// Minimal JSON reader and writer (System.Text.Json is not available on net48 without extra
/// DLLs). Values map to: <see cref="JsonObject"/>, <c>List&lt;object?&gt;</c>, string, long
/// (integers that fit), double, bool and null.
/// </summary>
public static class JsonText
{
    public static object? Parse(string text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        var reader = new Reader(text);
        reader.SkipWhitespace();
        var value = reader.ReadValue(0);
        reader.SkipWhitespace();
        if (!reader.AtEnd) throw new JsonException("Unexpected text after the JSON value", reader.Position);
        return value;
    }

    public static string Serialize(object? value, bool indented = true)
    {
        var sb = new StringBuilder();
        Write(sb, value, indented, 0);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, object? value, bool indented, int depth)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case string s:
                WriteString(sb, s);
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case double d:
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                break;
            case float f:
                Write(sb, (double)f, indented, depth);
                break;
            case decimal m:
                sb.Append(m.ToString(CultureInfo.InvariantCulture));
                break;
            case int or long or short or byte or uint or ushort or sbyte:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case ulong ul:
                sb.Append(ul.ToString(CultureInfo.InvariantCulture));
                break;
            case JsonObject obj:
                WriteObject(sb, obj, indented, depth);
                break;
            case IEnumerable list:
                WriteArray(sb, list, indented, depth);
                break;
            default:
                throw new ArgumentException("Type " + value.GetType().Name + " cannot be written as JSON.", nameof(value));
        }
    }

    private static void WriteObject(StringBuilder sb, JsonObject obj, bool indented, int depth)
    {
        if (obj.Count == 0) { sb.Append("{}"); return; }
        sb.Append('{');
        bool first = true;
        foreach (var member in obj)
        {
            if (!first) sb.Append(',');
            first = false;
            NewLine(sb, indented, depth + 1);
            WriteString(sb, member.Key);
            sb.Append(indented ? ": " : ":");
            Write(sb, member.Value, indented, depth + 1);
        }
        NewLine(sb, indented, depth);
        sb.Append('}');
    }

    private static void WriteArray(StringBuilder sb, IEnumerable list, bool indented, int depth)
    {
        sb.Append('[');
        bool first = true;
        foreach (var item in list)
        {
            if (!first) sb.Append(',');
            first = false;
            NewLine(sb, indented, depth + 1);
            Write(sb, item, indented, depth + 1);
        }
        if (!first) NewLine(sb, indented, depth);
        sb.Append(']');
    }

    private static void NewLine(StringBuilder sb, bool indented, int depth)
    {
        if (!indented) return;
        sb.Append('\n');
        sb.Append(' ', depth * 2);
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20 || c == '\u2028' || c == '\u2029')
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private sealed class Reader
    {
        private const int MaxDepth = 64;
        private readonly string _text;
        private int _pos;

        public Reader(string text)
        {
            _text = text;
            // Tolerate a UTF-8 byte order mark that survived decoding.
            if (_text.Length > 0 && _text[0] == '\uFEFF') _pos = 1;
        }

        public int Position => _pos;
        public bool AtEnd => _pos >= _text.Length;

        public void SkipWhitespace()
        {
            while (_pos < _text.Length)
            {
                char c = _text[_pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') _pos++;
                else break;
            }
        }

        public object? ReadValue(int depth)
        {
            if (depth > MaxDepth) throw new JsonException("JSON is nested too deeply", _pos);
            if (AtEnd) throw new JsonException("Unexpected end of JSON", _pos);
            char c = _text[_pos];
            switch (c)
            {
                case '{': return ReadObject(depth);
                case '[': return ReadArray(depth);
                case '"': return ReadString();
                case 't': Expect("true"); return true;
                case 'f': Expect("false"); return false;
                case 'n': Expect("null"); return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                    throw new JsonException("Unexpected character '" + c + "'", _pos);
            }
        }

        private JsonObject ReadObject(int depth)
        {
            var obj = new JsonObject();
            _pos++;
            SkipWhitespace();
            if (Peek() == '}') { _pos++; return obj; }
            while (true)
            {
                SkipWhitespace();
                if (Peek() != '"') throw new JsonException("Expected a property name", _pos);
                string name = ReadString();
                SkipWhitespace();
                if (Peek() != ':') throw new JsonException("Expected ':'", _pos);
                _pos++;
                SkipWhitespace();
                obj.Set(name, ReadValue(depth + 1));
                SkipWhitespace();
                char c = Peek();
                _pos++;
                if (c == ',') continue;
                if (c == '}') return obj;
                throw new JsonException("Expected ',' or '}'", _pos - 1);
            }
        }

        private List<object?> ReadArray(int depth)
        {
            var list = new List<object?>();
            _pos++;
            SkipWhitespace();
            if (Peek() == ']') { _pos++; return list; }
            while (true)
            {
                SkipWhitespace();
                list.Add(ReadValue(depth + 1));
                SkipWhitespace();
                char c = Peek();
                _pos++;
                if (c == ',') continue;
                if (c == ']') return list;
                throw new JsonException("Expected ',' or ']'", _pos - 1);
            }
        }

        private string ReadString()
        {
            _pos++; // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (AtEnd) throw new JsonException("Unterminated string", _pos);
                char c = _text[_pos++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (AtEnd) throw new JsonException("Unterminated escape", _pos);
                    char e = _text[_pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_pos + 4 > _text.Length) throw new JsonException("Bad unicode escape", _pos);
                            if (!int.TryParse(_text.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                throw new JsonException("Bad unicode escape", _pos);
                            sb.Append((char)code);
                            _pos += 4;
                            break;
                        default: throw new JsonException("Unknown escape '\\" + e + "'", _pos - 1);
                    }
                }
                else if (c < 0x20)
                {
                    throw new JsonException("Control character in string", _pos - 1);
                }
                else sb.Append(c);
            }
        }

        private object ReadNumber()
        {
            int start = _pos;
            if (Peek() == '-') _pos++;
            bool isInteger = true;
            while (!AtEnd)
            {
                char c = _text[_pos];
                if (c >= '0' && c <= '9') _pos++;
                else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { isInteger = false; _pos++; }
                else break;
            }
            string token = _text.Substring(start, _pos - start);
            if (isInteger && long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return l;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            throw new JsonException("Invalid number '" + token + "'", start);
        }

        private void Expect(string word)
        {
            if (string.CompareOrdinal(_text, _pos, word, 0, word.Length) != 0)
                throw new JsonException("Expected '" + word + "'", _pos);
            _pos += word.Length;
        }

        private char Peek() => AtEnd ? '\0' : _text[_pos];
    }
}

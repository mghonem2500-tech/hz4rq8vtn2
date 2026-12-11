using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CafeCashier.Services
{
    /// <summary>
    /// Small JSON writer and reader for the phone API. Kept in-house so the build does not
    /// need System.Web, which the WPF markup compiler cannot resolve.
    /// </summary>
    public static class Json
    {
        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }

            var text = value as string;
            if (text != null) { WriteString(sb, text); return; }

            if (value is bool) { sb.Append(((bool)value) ? "true" : "false"); return; }
            if (value is decimal) { sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is double) { sb.Append(((double)value).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (value is float) { sb.Append(((float)value).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (value is int || value is long || value is short || value is byte) { sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); return; }
            if (value is DateTime) { WriteString(sb, ((DateTime)value).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)); return; }

            var map = value as IDictionary;
            if (map != null)
            {
                sb.Append('{');
                var first = true;
                foreach (DictionaryEntry entry in map)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    Write(sb, entry.Value);
                }
                sb.Append('}');
                return;
            }

            var list = value as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                var first = true;
                foreach (var item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item);
                }
                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string text)
        {
            sb.Append('"');
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
            var parser = new Parser(text);
            var value = parser.ParseValue();
            var map = value as Dictionary<string, object>;
            return map ?? new Dictionary<string, object>();
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _index;

            public Parser(string text) { _text = text ?? ""; }

            public object ParseValue()
            {
                Skip();
                if (_index >= _text.Length) return null;
                var ch = _text[_index];
                if (ch == '{') return ParseMap();
                if (ch == '[') return ParseList();
                if (ch == '"') return ParseString();
                if (ch == 't') { _index += 4; return true; }
                if (ch == 'f') { _index += 5; return false; }
                if (ch == 'n') { _index += 4; return null; }
                return ParseNumber();
            }

            private Dictionary<string, object> ParseMap()
            {
                var map = new Dictionary<string, object>();
                _index++; // {
                Skip();
                if (_index < _text.Length && _text[_index] == '}') { _index++; return map; }
                while (_index < _text.Length)
                {
                    Skip();
                    var key = ParseString();
                    Skip();
                    if (_index < _text.Length && _text[_index] == ':') _index++;
                    var value = ParseValue();
                    if (key != null) map[key] = value;
                    Skip();
                    if (_index < _text.Length && _text[_index] == ',') { _index++; continue; }
                    if (_index < _text.Length && _text[_index] == '}') { _index++; break; }
                    break;
                }
                return map;
            }

            private List<object> ParseList()
            {
                var list = new List<object>();
                _index++; // [
                Skip();
                if (_index < _text.Length && _text[_index] == ']') { _index++; return list; }
                while (_index < _text.Length)
                {
                    list.Add(ParseValue());
                    Skip();
                    if (_index < _text.Length && _text[_index] == ',') { _index++; continue; }
                    if (_index < _text.Length && _text[_index] == ']') { _index++; break; }
                    break;
                }
                return list;
            }

            private string ParseString()
            {
                if (_index >= _text.Length || _text[_index] != '"') return null;
                _index++;
                var sb = new StringBuilder();
                while (_index < _text.Length)
                {
                    var ch = _text[_index++];
                    if (ch == '"') break;
                    if (ch != '\\') { sb.Append(ch); continue; }
                    if (_index >= _text.Length) break;
                    var esc = _text[_index++];
                    switch (esc)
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
                            if (_index + 4 <= _text.Length)
                            {
                                int code;
                                if (int.TryParse(_text.Substring(_index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    sb.Append((char)code);
                                _index += 4;
                            }
                            break;
                    }
                }
                return sb.ToString();
            }

            private object ParseNumber()
            {
                var start = _index;
                while (_index < _text.Length)
                {
                    var ch = _text[_index];
                    if ((ch >= '0' && ch <= '9') || ch == '-' || ch == '+' || ch == '.' || ch == 'e' || ch == 'E') _index++;
                    else break;
                }
                var raw = _text.Substring(start, _index - start);
                decimal parsed;
                if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed)) return parsed;
                return raw;
            }

            private void Skip()
            {
                while (_index < _text.Length && char.IsWhiteSpace(_text[_index])) _index++;
            }
        }
    }
}

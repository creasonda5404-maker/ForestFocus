using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>
    /// Small, dependency-free JSON reader/writer for the handful of network payloads the app reads (music player events,
    /// lyrics, link previews). Objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;, numbers double,
    /// plus string / bool / null. Input is untrusted: depth and size are bounded and nothing ever throws out of TryParse.
    /// </summary>
    public static class Json
    {
        private const int MaxDepth = 64;

        public static bool TryParse(string s, out object value)
        {
            value = null;
            if (s == null) return false;
            try
            {
                int i = 0;
                value = ReadValue(s, ref i, 0);
                SkipWs(s, ref i);
                if (i != s.Length) { value = null; return false; }
                return true;
            }
            catch (FormatException) { value = null; return false; }
            catch (ArgumentException) { value = null; return false; }
            catch (OverflowException) { value = null; return false; }
        }

        public static object Parse(string s)
        {
            object v;
            return TryParse(s, out v) ? v : null;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++; else break;
            }
        }

        private static object ReadValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("too deep");
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("key expected");
                    string key = ReadString(s, ref i);
                    SkipWs(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("':' expected");
                    i++;
                    d[key] = ReadValue(s, ref i, depth + 1);
                    SkipWs(s, ref i);
                    if (i >= s.Length) throw new FormatException("unexpected end");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return d; }
                    throw new FormatException("',' or '}' expected");
                }
            }
            if (c == '[')
            {
                i++;
                var l = new List<object>();
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(ReadValue(s, ref i, depth + 1));
                    SkipWs(s, ref i);
                    if (i >= s.Length) throw new FormatException("unexpected end");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("',' or ']' expected");
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (c == 't') { Expect(s, ref i, "true"); return true; }
            if (c == 'f') { Expect(s, ref i, "false"); return false; }
            if (c == 'n') { Expect(s, ref i, "null"); return null; }
            if (c == '-' || (c >= '0' && c <= '9'))
            {
                int start = i;
                if (s[i] == '-') i++;
                while (i < s.Length)
                {
                    char n = s[i];
                    if ((n >= '0' && n <= '9') || n == '.' || n == 'e' || n == 'E' || n == '+' || n == '-') i++; else break;
                }
                return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            throw new FormatException("unexpected character");
        }

        private static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw new FormatException("bad literal");
            i += word.Length;
        }

        private static string ReadString(string s, ref int i)
        {
            i++; // opening quote
            StringBuilder sb = null;
            int start = i;
            while (true)
            {
                if (i >= s.Length) throw new FormatException("unterminated string");
                char c = s[i];
                if (c == '"')
                {
                    string tail = s.Substring(start, i - start);
                    i++;
                    return sb == null ? tail : sb.Append(tail).ToString();
                }
                if (c == '\\')
                {
                    if (sb == null) sb = new StringBuilder();
                    sb.Append(s, start, i - start);
                    i++;
                    if (i >= s.Length) throw new FormatException("bad escape");
                    char e = s[i++];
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
                            if (i + 4 > s.Length) throw new FormatException("bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw new FormatException("bad escape");
                    }
                    start = i;
                    continue;
                }
                i++;
            }
        }

        // ------------------------------------------------------------------ navigation ("a.b.0.c")

        public static object At(object root, string path)
        {
            object cur = root;
            if (string.IsNullOrEmpty(path)) return cur;
            foreach (string part in path.Split('.'))
            {
                var d = cur as Dictionary<string, object>;
                if (d != null)
                {
                    if (!d.TryGetValue(part, out cur)) return null;
                    continue;
                }
                var l = cur as List<object>;
                int idx;
                if (l != null && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out idx) && idx < l.Count)
                {
                    cur = l[idx];
                    continue;
                }
                return null;
            }
            return cur;
        }

        public static string Str(object root, string path, string fallback = null)
        {
            object v = At(root, path);
            var s = v as string;
            if (s != null) return s;
            if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
            if (v is bool) return (bool)v ? "true" : "false";
            return fallback;
        }

        public static double Num(object root, string path, double fallback = 0)
        {
            object v = At(root, path);
            if (v is double) return (double)v;
            var s = v as string;
            double d;
            if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return fallback;
        }

        public static bool Bool(object root, string path, bool fallback = false)
        {
            object v = At(root, path);
            if (v is bool) return (bool)v;
            return fallback;
        }

        public static bool Has(object root, string path) { return At(root, path) != null; }

        public static List<object> List(object root, string path)
        {
            return At(root, path) as List<object> ?? new List<object>();
        }

        public static Dictionary<string, object> Obj(object root, string path)
        {
            return At(root, path) as Dictionary<string, object>;
        }

        // ------------------------------------------------------------------ writing

        public static string Quote(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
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
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string Write(object v)
        {
            var sb = new StringBuilder();
            WriteValue(sb, v, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object v, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("too deep");
            if (v == null) { sb.Append("null"); return; }
            var s = v as string;
            if (s != null) { sb.Append(Quote(s)); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            var d = v as IDictionary<string, object>;
            if (d != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(Quote(kv.Key)).Append(':');
                    WriteValue(sb, kv.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }
            var l = v as System.Collections.IEnumerable;
            if (l != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object o in l)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, o, depth + 1);
                }
                sb.Append(']');
                return;
            }
            if (v is double || v is float)
            {
                double x = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(x) || double.IsInfinity(x)) { sb.Append("null"); return; }
                sb.Append(x.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (v is int || v is long || v is short || v is byte || v is uint || v is ulong)
            {
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
            }
            sb.Append(Quote(Convert.ToString(v, CultureInfo.InvariantCulture)));
        }
    }
}

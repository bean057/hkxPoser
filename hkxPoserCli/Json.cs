using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using SharpDX;

namespace hkxPoserCli
{
    /// Ordered JSON object (keys keep insertion order in the output).
    public class JObj : IEnumerable<KeyValuePair<string, object>>
    {
        readonly List<KeyValuePair<string, object>> items = new List<KeyValuePair<string, object>>();

        public void Add(string key, object value)
        {
            items.Add(new KeyValuePair<string, object>(key, value));
        }

        public object this[string key]
        {
            set { Add(key, value); }
        }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() { return items.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return items.GetEnumerator(); }
    }

    /// Number with a fixed number of decimals in the output.
    public struct JNum
    {
        public readonly double Value;
        public readonly int Decimals;
        public JNum(double value, int decimals) { Value = value; Decimals = decimals; }
    }

    public static class Json
    {
        // ---------------- output ----------------

        public static JNum N(double v, int decimals) { return new JNum(v, decimals); }

        public static JNum[] V(Vector3 v, int decimals)
        {
            return new[] { N(v.X, decimals), N(v.Y, decimals), N(v.Z, decimals) };
        }

        public static JNum[] Q(Quaternion q)
        {
            return new[] { N(q.X, 6), N(q.Y, 6), N(q.Z, 6), N(q.W, 6) };
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Write(sb, Normalize(value), 0);
            sb.Append('\n');
            return sb.ToString();
        }

        const int InlineLimit = 150;

        static void Write(StringBuilder sb, object value, int indent)
        {
            string inline = Inline(value);
            if (inline != null && (inline.Length <= InlineLimit || !(value is JObj || value is IList)))
            {
                sb.Append(inline);
                return;
            }

            string pad = new string(' ', (indent + 1) * 2);
            string end = new string(' ', indent * 2);
            var obj = value as JObj;
            if (obj != null)
            {
                sb.Append("{\n");
                bool first = true;
                foreach (var kv in obj)
                {
                    if (!first) sb.Append(",\n");
                    first = false;
                    sb.Append(pad).Append(Str(kv.Key)).Append(": ");
                    Write(sb, kv.Value, indent + 1);
                }
                sb.Append('\n').Append(end).Append('}');
                return;
            }
            var list = (IList)value;
            sb.Append("[\n");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append(pad);
                Write(sb, list[i], indent + 1);
            }
            sb.Append('\n').Append(end).Append(']');
        }

        /// Parsed JSON (dictionaries, object[], decimal) -> the types the writer knows.
        static object Normalize(object value)
        {
            var dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                var o = new JObj();
                foreach (var kv in dict) o.Add(kv.Key, Normalize(kv.Value));
                return o;
            }
            if (value is object[]) return ((object[])value).Select(Normalize).ToList();
            if (value is JObj)
            {
                var o = new JObj();
                foreach (var kv in (JObj)value) o.Add(kv.Key, Normalize(kv.Value));
                return o;
            }
            if (value is IList && !(value is JNum[]) && !(value is int[]))
                return ((IList)value).Cast<object>().Select(Normalize).ToList();
            if (value is decimal) return Convert.ToDouble(value);
            return value;
        }

        /// Single-line form, or null if a nested object/array makes it too long.
        static string Inline(object value)
        {
            if (value == null) return "null";
            if (value is string) return Str((string)value);
            if (value is bool) return (bool)value ? "true" : "false";
            if (value is JNum) return Num((JNum)value);
            if (value is int || value is long || value is short) return Convert.ToString(value, CultureInfo.InvariantCulture);
            if (value is float || value is double) return Num(new JNum(Convert.ToDouble(value), 4));

            var obj = value as JObj;
            if (obj != null)
            {
                var parts = new List<string>();
                foreach (var kv in obj)
                {
                    string v = Inline(kv.Value);
                    if (v == null || v.Length > InlineLimit) return null;
                    parts.Add(Str(kv.Key) + ": " + v);
                }
                string s = "{" + string.Join(", ", parts) + "}";
                return s.Length <= InlineLimit ? s : null;
            }
            var list = value as IList;
            if (list != null)
            {
                var parts = new List<string>();
                foreach (object o in list)
                {
                    string v = Inline(o);
                    if (v == null) return null;
                    parts.Add(v);
                }
                string s = "[" + string.Join(", ", parts) + "]";
                // plain number / string arrays stay on one line however long they are
                bool scalars = list.Cast<object>().All(o => !(o is JObj) && !(o is IList));
                return s.Length <= InlineLimit || scalars ? s : null;
            }
            throw new ArgumentException("cannot write " + value.GetType().Name + " as JSON");
        }

        static string Num(JNum n)
        {
            if (double.IsNaN(n.Value) || double.IsInfinity(n.Value)) return "null";
            double r = Math.Round(n.Value, n.Decimals);
            if (r == 0) r = 0; // no "-0"
            return r.ToString("0." + new string('#', Math.Max(1, n.Decimals)), CultureInfo.InvariantCulture);
        }

        static string Str(string s)
        {
            var sb = new StringBuilder("\"");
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
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        // ---------------- input ----------------

        public static object Parse(string text)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return serializer.DeserializeObject(text);
        }

        public static IDictionary<string, object> AsObject(object o, string what)
        {
            var d = o as IDictionary<string, object>;
            if (d == null) throw new CliError(what + " must be a JSON object");
            return d;
        }

        public static object[] AsArray(object o, string what)
        {
            var a = o as object[];
            if (a == null) throw new CliError(what + " must be a JSON array");
            return a;
        }

        public static float AsFloat(object o, string what)
        {
            try { return Convert.ToSingle(o, CultureInfo.InvariantCulture); }
            catch { throw new CliError(what + " must be a number"); }
        }

        public static int AsInt(object o, string what)
        {
            float f = AsFloat(o, what);
            if (f != Math.Floor(f)) throw new CliError(what + " must be a whole number");
            return (int)f;
        }

        public static Vector3 AsVector3(object o, string what)
        {
            object[] a = AsArray(o, what);
            if (a.Length != 3) throw new CliError(what + " must be [x, y, z]");
            return new Vector3(AsFloat(a[0], what), AsFloat(a[1], what), AsFloat(a[2], what));
        }
    }
}

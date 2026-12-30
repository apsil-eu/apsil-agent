using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Apsil.Agent.Common
{
    public static partial class JsonUtil
    {
        public static string Serialize(object value)
        {
            return Serialize(value, 256);
        }

        public static string Serialize(object value, int initialCapacity)
        {
            StringBuilder sb = new StringBuilder(initialCapacity > 0 ? initialCapacity : 256);
            WriteValue(sb, value);
            return sb.ToString();
        }

        public static string SerializePretty(object value)
        {
            StringBuilder sb = new StringBuilder(512);
            WriteValuePretty(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WriteValuePretty(StringBuilder sb, object value, int indent)
        {
            if (value == null || value is string || value is bool ||
                value is int || value is uint || value is long || value is ulong ||
                value is float || value is double ||
                value is byte || value is sbyte || value is short || value is ushort || value is decimal)
            {
                WriteValue(sb, value);
                return;
            }

            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                bool first = true;
                foreach (KeyValuePair<string, object> kvp in dict)
                {
                    if (!first) sb.Append(",\n");
                    first = false;
                    AppendIndent(sb, indent + 2);
                    WriteString(sb, kvp.Key);
                    sb.Append(": ");
                    WriteValuePretty(sb, kvp.Value, indent + 2);
                }
                sb.Append('\n');
                AppendIndent(sb, indent);
                sb.Append('}');
                return;
            }

            IDictionary genericDict = value as IDictionary;
            if (genericDict != null)
            {
                if (genericDict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                bool first = true;
                foreach (DictionaryEntry entry in genericDict)
                {
                    if (!first) sb.Append(",\n");
                    first = false;
                    AppendIndent(sb, indent + 2);
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(": ");
                    WriteValuePretty(sb, entry.Value, indent + 2);
                }
                sb.Append('\n');
                AppendIndent(sb, indent);
                sb.Append('}');
                return;
            }

            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                List<object> items = new List<object>();
                foreach (object item in enumerable) items.Add(item);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(",\n");
                    AppendIndent(sb, indent + 2);
                    WriteValuePretty(sb, items[i], indent + 2);
                }
                sb.Append('\n');
                AppendIndent(sb, indent);
                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void AppendIndent(StringBuilder sb, int spaces)
        {
            for (int i = 0; i < spaces; i++) sb.Append(' ');
        }

        public static void WriteValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            string str = value as string;
            if (str != null) { WriteString(sb, str); return; }
            if (value is bool) { sb.Append((bool)value ? "true" : "false"); return; }
            if (value is int) { sb.Append(((int)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is uint) { sb.Append(((uint)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is long) { sb.Append(((long)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is ulong) { sb.Append(((ulong)value).ToString(CultureInfo.InvariantCulture)); return; }
            if (value is float)
            {
                float f = (float)value;
                sb.Append((float.IsNaN(f) || float.IsInfinity(f)) ? "null" : f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                double d = (double)value;
                sb.Append((double.IsNaN(d) || double.IsInfinity(d)) ? "null" : d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is byte || value is sbyte || value is short || value is ushort || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null) { WriteObject(sb, dict); return; }
            IDictionary genericDict = value as IDictionary;
            if (genericDict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in genericDict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    WriteValue(sb, entry.Value);
                }
                sb.Append('}');
                return;
            }
            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in enumerable)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public static void WriteObject(StringBuilder sb, IDictionary<string, object> dict)
        {
            if (dict == null) { sb.Append("null"); return; }
            sb.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, object> kvp in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, kvp.Key);
                sb.Append(':');
                WriteValue(sb, kvp.Value);
            }
            sb.Append('}');
        }

        public static void WriteString(StringBuilder sb, string value)
        {
            if (value == null) { sb.Append("null"); return; }
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static object Parse(string json)
        {
            if (json == null) throw new ArgumentNullException("json");
            Parser parser = new Parser(json);
            object result = parser.ParseValue();
            parser.SkipWhitespace();
            if (!parser.End)
                throw new FormatException("Unexpected trailing characters in JSON at position " + parser.Position);
            return result;
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            Dictionary<string, object> obj = Parse(json) as Dictionary<string, object>;
            if (obj == null) throw new FormatException("Expected JSON object at root.");
            return obj;
        }

        public static string GetString(IDictionary<string, object> obj, string key, string defaultValue)
        {
            if (obj == null || key == null) return defaultValue;
            object val;
            if (!obj.TryGetValue(key, out val) || val == null) return defaultValue;
            string s = val as string;
            return s != null ? s : Convert.ToString(val, CultureInfo.InvariantCulture);
        }

        public static bool TryGetLong(object val, out long result)
        {
            if (val is long) { result = (long)val; return true; }
            if (val is int) { result = (int)val; return true; }
            if (val is uint) { result = (uint)val; return true; }
            if (val is ulong)
            {
                ulong u = (ulong)val;
                if (u <= (ulong)long.MaxValue) { result = (long)u; return true; }
                result = 0; return false;
            }
            result = 0; return false;
        }

        public static bool TryGetULong(object val, out ulong result)
        {
            if (val is ulong) { result = (ulong)val; return true; }
            if (val is long)
            {
                long l = (long)val;
                if (l >= 0) { result = (ulong)l; return true; }
                result = 0; return false;
            }
            if (val is int)
            {
                int i = (int)val;
                if (i >= 0) { result = (ulong)i; return true; }
                result = 0; return false;
            }
            if (val is uint) { result = (uint)val; return true; }
            result = 0; return false;
        }

        public static bool TryGetDouble(object val, out double result)
        {
            if (val is double) { result = (double)val; return true; }
            if (val is float) { result = (float)val; return true; }
            if (val is long) { result = (long)val; return true; }
            if (val is ulong) { result = (ulong)val; return true; }
            if (val is int) { result = (int)val; return true; }
            if (val is uint) { result = (uint)val; return true; }
            result = 0; return false;
        }

        public static bool TryGetBool(object val, out bool result)
        {
            if (val is bool) { result = (bool)val; return true; }
            result = false; return false;
        }
    }
}

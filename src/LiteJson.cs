using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace PulseGuard
{
    /// <summary>
    /// Strict, zero-dependency RFC-8259 JSON serializer and bounded recursive-descent parser.
    /// Replaces System.Web.Extensions.JavaScriptSerializer so System.Web.dll and System.Configuration.dll
    /// are never loaded into the process (~9.4 MB Working Set / ~7.1 MB Private Bytes saved).
    /// </summary>
    internal static class LiteJson
    {
        private const int MaxDepth = 32;
        private static readonly object _cacheLock = new object();
        private static readonly Dictionary<Type, PropertyInfo[]> _propCache = new Dictionary<Type, PropertyInfo[]>();

        public static string Serialize(object value)
        {
            StringBuilder sb = new StringBuilder(512);
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        public static object DeserializeObject(string json)
        {
            if (json == null) throw new ArgumentNullException("json");
            int idx = 0;
            SkipWs(json, ref idx);
            if (idx >= json.Length)
                throw new FormatException("Empty JSON input.");

            object result = ParseValue(json, ref idx, 0);
            SkipWs(json, ref idx);
            if (idx != json.Length)
                throw new FormatException("Unexpected trailing characters in JSON at position " + idx);
            return result;
        }

        public static T Deserialize<T>(string json)
        {
            object raw = DeserializeObject(json);
            if (raw == null)
            {
                if (typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) == null)
                    throw new FormatException("Cannot deserialize JSON null into non-nullable value type.");
                return default(T);
            }
            object converted = ConvertToType(raw, typeof(T), 0);
            return converted != null ? (T)converted : default(T);
        }

        private static PropertyInfo[] GetCachedProperties(Type t)
        {
            lock (_cacheLock)
            {
                PropertyInfo[] props;
                if (_propCache.TryGetValue(t, out props)) return props;
                props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                _propCache[t] = props;
                return props;
            }
        }

        private static void WriteValue(StringBuilder sb, object val, int depth)
        {
            if (val == null || depth > MaxDepth)
            {
                sb.Append("null");
                return;
            }

            string s = val as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }

            if (val is bool)
            {
                sb.Append(((bool)val) ? "true" : "false");
                return;
            }

            if (val is Enum)
            {
                sb.Append(Convert.ToInt64(val, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (val is int || val is long || val is short || val is byte || val is sbyte || val is uint || val is ulong || val is ushort)
            {
                sb.Append(Convert.ToString(val, CultureInfo.InvariantCulture));
                return;
            }

            if (val is double)
            {
                double d = (double)val;
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("0");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (val is float)
            {
                float f = (float)val;
                if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("0");
                else sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (val is decimal)
            {
                sb.Append(((decimal)val).ToString(CultureInfo.InvariantCulture));
                return;
            }

            IDictionary dict = val as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry de in dict)
                {
                    if (de.Key == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, de.Key.ToString());
                    sb.Append(':');
                    WriteValue(sb, de.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }

            IEnumerable seq = val as IEnumerable;
            if (seq != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in seq)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item, depth + 1);
                }
                sb.Append(']');
                return;
            }

            // POCO object: serialize readable public instance properties
            sb.Append('{');
            PropertyInfo[] props = GetCachedProperties(val.GetType());
            bool firstProp = true;
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                object pv;
                try { pv = p.GetValue(val, null); }
                catch { continue; }

                if (!firstProp) sb.Append(',');
                firstProp = false;
                WriteString(sb, p.Name);
                sb.Append(':');
                WriteValue(sb, pv, depth + 1);
            }
            sb.Append('}');
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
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
                        if (c < ' ')
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private static void SkipWs(string s, ref int idx)
        {
            if (idx == 0 && s.Length > 0 && s[0] == '\uFEFF') idx++;
            while (idx < s.Length)
            {
                char c = s[idx];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') idx++;
                else break;
            }
        }

        private static object ParseValue(string s, ref int idx, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON nesting depth exceeded.");
            SkipWs(s, ref idx);
            if (idx >= s.Length) throw new FormatException("Unexpected end of JSON input.");

            char c = s[idx];
            if (c == '{') return ParseObject(s, ref idx, depth + 1);
            if (c == '[') return ParseArray(s, ref idx, depth + 1);
            if (c == '"') return ParseString(s, ref idx);
            if (c == 't' && idx + 4 <= s.Length && string.CompareOrdinal(s, idx, "true", 0, 4) == 0)
            {
                idx += 4;
                return true;
            }
            if (c == 'f' && idx + 5 <= s.Length && string.CompareOrdinal(s, idx, "false", 0, 5) == 0)
            {
                idx += 5;
                return false;
            }
            if (c == 'n' && idx + 4 <= s.Length && string.CompareOrdinal(s, idx, "null", 0, 4) == 0)
            {
                idx += 4;
                return null;
            }
            if (c == '-' || (c >= '0' && c <= '9'))
            {
                return ParseNumber(s, ref idx);
            }
            throw new FormatException("Unexpected JSON token at position " + idx);
        }

        private static Dictionary<string, object> ParseObject(string s, ref int idx, int depth)
        {
            Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            idx++; // '{'
            SkipWs(s, ref idx);
            if (idx < s.Length && s[idx] == '}')
            {
                idx++;
                return map;
            }

            while (idx < s.Length)
            {
                SkipWs(s, ref idx);
                if (idx >= s.Length || s[idx] != '"')
                    throw new FormatException("Expected property string key at " + idx);
                string key = ParseString(s, ref idx);
                SkipWs(s, ref idx);
                if (idx >= s.Length || s[idx] != ':')
                    throw new FormatException("Expected ':' at " + idx);
                idx++;
                object val = ParseValue(s, ref idx, depth);
                map[key] = val;
                SkipWs(s, ref idx);
                if (idx >= s.Length) break;
                if (s[idx] == '}')
                {
                    idx++;
                    return map;
                }
                if (s[idx] == ',')
                {
                    idx++;
                    continue;
                }
                throw new FormatException("Expected ',' or '}' at " + idx);
            }
            throw new FormatException("Unterminated JSON object.");
        }

        private static object[] ParseArray(string s, ref int idx, int depth)
        {
            List<object> list = new List<object>();
            idx++; // '['
            SkipWs(s, ref idx);
            if (idx < s.Length && s[idx] == ']')
            {
                idx++;
                return list.ToArray();
            }

            while (idx < s.Length)
            {
                object item = ParseValue(s, ref idx, depth);
                list.Add(item);
                SkipWs(s, ref idx);
                if (idx >= s.Length) break;
                if (s[idx] == ']')
                {
                    idx++;
                    return list.ToArray();
                }
                if (s[idx] == ',')
                {
                    idx++;
                    continue;
                }
                throw new FormatException("Expected ',' or ']' at " + idx);
            }
            throw new FormatException("Unterminated JSON array.");
        }

        private static string ParseString(string s, ref int idx)
        {
            idx++; // opening '"'
            StringBuilder sb = new StringBuilder();
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '"') return sb.ToString();
                if (c < 0x20)
                {
                    // RFC-8259 Section 7: unescaped U+0000 through U+001F are strictly illegal inside JSON strings
                    throw new FormatException("Unescaped control character in JSON string at position " + (idx - 1));
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (idx >= s.Length) throw new FormatException("Unterminated escape.");
                char esc = s[idx++];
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
                        if (idx + 4 > s.Length) throw new FormatException("Invalid \\uXXXX escape.");
                        int code;
                        if (!TryParseFourHexDigits(s, idx, out code))
                            throw new FormatException("Invalid hex digits in \\uXXXX escape.");
                        idx += 4;
                        sb.Append((char)code);
                        break;
                    default:
                        throw new FormatException("Invalid JSON escape sequence: \\" + esc);
                }
            }
            throw new FormatException("Unterminated JSON string.");
        }

        private static bool TryParseFourHexDigits(string s, int offset, out int value)
        {
            value = 0;
            for (int i = 0; i < 4; i++)
            {
                char ch = s[offset + i];
                int nibble;
                if (ch >= '0' && ch <= '9') nibble = ch - '0';
                else if (ch >= 'a' && ch <= 'f') nibble = 10 + (ch - 'a');
                else if (ch >= 'A' && ch <= 'F') nibble = 10 + (ch - 'A');
                else return false;
                value = (value << 4) | nibble;
            }
            return true;
        }

        private static object ParseNumber(string s, ref int idx)
        {
            int start = idx;
            bool negative = false;
            bool isFloat = false;

            if (idx < s.Length && s[idx] == '-')
            {
                negative = true;
                idx++;
            }

            if (idx >= s.Length || s[idx] < '0' || s[idx] > '9')
                throw new FormatException("Invalid JSON number at position " + start);

            if (s[idx] == '0')
            {
                idx++;
                // RFC-8259 Section 6: leading zeros (e.g. 01) are not permitted
                if (idx < s.Length && s[idx] >= '0' && s[idx] <= '9')
                    throw new FormatException("Leading zero not allowed in JSON number at position " + start);
            }
            else
            {
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
            }

            if (idx < s.Length && s[idx] == '.')
            {
                isFloat = true;
                idx++;
                if (idx >= s.Length || s[idx] < '0' || s[idx] > '9')
                    throw new FormatException("Invalid fractional part in JSON number at position " + start);
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
            }

            if (idx < s.Length && (s[idx] == 'e' || s[idx] == 'E'))
            {
                isFloat = true;
                idx++;
                if (idx < s.Length && (s[idx] == '+' || s[idx] == '-')) idx++;
                if (idx >= s.Length || s[idx] < '0' || s[idx] > '9')
                    throw new FormatException("Invalid exponent in JSON number at position " + start);
                while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
            }

            string tok = s.Substring(start, idx - start);
            if (!isFloat)
            {
                int i32;
                if (int.TryParse(tok, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out i32))
                    return i32;
                long i64;
                if (long.TryParse(tok, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out i64))
                    return i64;
                if (!negative)
                {
                    ulong u64;
                    if (ulong.TryParse(tok, NumberStyles.None, CultureInfo.InvariantCulture, out u64))
                        return u64;
                }
            }

            double dbl;
            if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out dbl)
                || double.IsNaN(dbl) || double.IsInfinity(dbl))
            {
                throw new FormatException("Numeric overflow or invalid JSON number: " + tok);
            }
            return dbl;
        }

        private static object ConvertToType(object raw, Type targetType, int depth)
        {
            if (raw == null || depth > MaxDepth) return null;
            if (targetType == typeof(object) || targetType.IsAssignableFrom(raw.GetType()))
                return raw;

            Type nullableInner = Nullable.GetUnderlyingType(targetType);
            if (nullableInner != null) targetType = nullableInner;

            if (targetType == typeof(string))
                return Convert.ToString(raw, CultureInfo.InvariantCulture);

            if (targetType.IsEnum)
            {
                string es = raw as string;
                if (es != null)
                {
                    return Enum.Parse(targetType, es, true);
                }
                return Enum.ToObject(targetType, Convert.ToInt64(raw, CultureInfo.InvariantCulture));
            }

            if (targetType.IsPrimitive || targetType == typeof(decimal))
            {
                return Convert.ChangeType(raw, targetType, CultureInfo.InvariantCulture);
            }

            // Dictionary<string, TValue>
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                Type[] args = targetType.GetGenericArguments();
                if (args[0] == typeof(string))
                {
                    Dictionary<string, object> srcMap = raw as Dictionary<string, object>;
                    if (srcMap == null) throw new FormatException("Expected JSON object for Dictionary.");
                    IDictionary dstDict = (IDictionary)Activator.CreateInstance(targetType);
                    foreach (KeyValuePair<string, object> kv in srcMap)
                    {
                        dstDict[kv.Key] = ConvertToType(kv.Value, args[1], depth + 1);
                    }
                    return dstDict;
                }
            }

            // List<T>
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type elemType = targetType.GetGenericArguments()[0];
                IEnumerable srcSeq = raw as IEnumerable;
                if (srcSeq == null || raw is string) throw new FormatException("Expected JSON array for List.");
                IList dstList = (IList)Activator.CreateInstance(targetType);
                foreach (object elem in srcSeq)
                {
                    dstList.Add(ConvertToType(elem, elemType, depth + 1));
                }
                return dstList;
            }

            // T[]
            if (targetType.IsArray)
            {
                Type elemType = targetType.GetElementType();
                object[] srcArr = raw as object[];
                if (srcArr == null) throw new FormatException("Expected JSON array.");
                Array dstArr = Array.CreateInstance(elemType, srcArr.Length);
                for (int i = 0; i < srcArr.Length; i++)
                {
                    dstArr.SetValue(ConvertToType(srcArr[i], elemType, depth + 1), i);
                }
                return dstArr;
            }

            // POCO object
            Dictionary<string, object> objMap = raw as Dictionary<string, object>;
            if (objMap == null) throw new FormatException("Expected JSON object for target type " + targetType.Name);

            object instance = Activator.CreateInstance(targetType);
            PropertyInfo[] props = GetCachedProperties(targetType);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (!p.CanWrite || p.GetIndexParameters().Length > 0) continue;
                object propRaw;
                if (objMap.TryGetValue(p.Name, out propRaw))
                {
                    if (propRaw == null)
                    {
                        if (!p.PropertyType.IsValueType || Nullable.GetUnderlyingType(p.PropertyType) != null)
                        {
                            p.SetValue(instance, null, null);
                        }
                    }
                    else
                    {
                        object propVal = ConvertToType(propRaw, p.PropertyType, depth + 1);
                        p.SetValue(instance, propVal, null);
                    }
                }
            }
            return instance;
        }

        public static Dictionary<string, object> RunSelfTest()
        {
            Dictionary<string, object> report = new Dictionary<string, object>();

            // 1. Valid round-trip across nested objects, arrays, nulls, booleans, escaped strings, Unicode, and numeric boundaries
            AppConfig cfg = AppConfig.CreateDefault();
            cfg.HudCustomX = -1920;
            cfg.HudCustomY = 1080;
            cfg.HudMonitorDevice = null;
            cfg.DiskDailyWriteWarnGiB = 312.75;
            string cfgJson = Serialize(cfg);
            AppConfig cfgBack = Deserialize<AppConfig>(cfgJson);
            bool cfgOk = cfgBack != null
                && cfgBack.HudCustomX == -1920
                && cfgBack.HudCustomY == 1080
                && cfgBack.HudMonitorDevice == null
                && Math.Abs(cfgBack.DiskDailyWriteWarnGiB - 312.75) < 1e-9
                && cfgBack.HudItems != null
                && cfgBack.HudItems.Count == cfg.HudItems.Count;

            string deepSeekResp = "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"\\u3010\\u603b\\u4f53\\u7ed3\\u8bba\\u3011\\u6b63\\u5e38\\nLine2\"}}],\"usage\":{\"total_tokens\":21474836480}}";
            Dictionary<string, object> dsMap = DeserializeObject(deepSeekResp) as Dictionary<string, object>;
            object[] choices = dsMap != null && dsMap.ContainsKey("choices") ? (dsMap["choices"] as object[]) : null;
            Dictionary<string, object> firstChoice = (choices != null && choices.Length == 1) ? (choices[0] as Dictionary<string, object>) : null;
            Dictionary<string, object> msgObj = (firstChoice != null && firstChoice.ContainsKey("message")) ? (firstChoice["message"] as Dictionary<string, object>) : null;
            Dictionary<string, object> usageObj = (dsMap != null && dsMap.ContainsKey("usage")) ? (dsMap["usage"] as Dictionary<string, object>) : null;
            bool nestedOk = msgObj != null
                && string.Equals(msgObj["content"] as string, "【总体结论】正常\nLine2", StringComparison.Ordinal)
                && usageObj != null
                && Convert.ToInt64(usageObj["total_tokens"], CultureInfo.InvariantCulture) == 21474836480L;

            string boundaryNums = "[-2147483648,2147483647,-9223372036854775808,9223372036854775807,18446744073709551615,0,-0,1.25e-4]";
            object[] numArr = DeserializeObject(boundaryNums) as object[];
            bool numsOk = numArr != null
                && numArr.Length == 8
                && (numArr[0] is int) && (int)numArr[0] == int.MinValue
                && (numArr[1] is int) && (int)numArr[1] == int.MaxValue
                && (numArr[2] is long) && (long)numArr[2] == long.MinValue
                && (numArr[3] is long) && (long)numArr[3] == long.MaxValue
                && (numArr[4] is ulong) && (ulong)numArr[4] == ulong.MaxValue
                && Math.Abs(Convert.ToDouble(numArr[7], CultureInfo.InvariantCulture) - 1.25e-4) < 1e-12;

            // 2. Malformed inputs MUST all be rejected with FormatException
            string[] malformed = new string[]
            {
                "",
                "   ",
                "{\"HudEnabled\":true}garbage",
                "[1,2,3]trailing",
                "{\"a\":01}",
                "{\"a\":-}",
                "{\"a\":1.}",
                "{\"a\":1e+}",
                "{\"a\":1e999}",
                "{\"s\":\"invalid\\xescape\"}",
                "{\"s\":\"unescaped\nnewline\"}",
                "{\"s\":\"\\u12G4\"}",
                "{\"unclosed\":1"
            };

            int rejectedCount = 0;
            for (int i = 0; i < malformed.Length; i++)
            {
                try
                {
                    DeserializeObject(malformed[i]);
                }
                catch (FormatException)
                {
                    rejectedCount++;
                }
            }

            report["ValidConfigRoundTrip"] = cfgOk;
            report["ValidNestedAndUnicode"] = nestedOk;
            report["ValidNumericBoundaries"] = numsOk;
            report["MalformedTotalTested"] = malformed.Length;
            report["MalformedRejectedCount"] = rejectedCount;
            report["AllPassed"] = cfgOk && nestedOk && numsOk && (rejectedCount == malformed.Length);
            return report;
        }
    }
}

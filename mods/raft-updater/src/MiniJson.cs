using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RaftUpdater
{
    internal static class MiniJson
    {
        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;

            int index = 0;
            return ParseValue(json, ref index);
        }

        private static object ParseValue(string s, ref int index)
        {
            SkipWhitespace(s, ref index);
            if (index >= s.Length)
                return null;

            char c = s[index];
            if (c == '{')
                return ParseObject(s, ref index);
            if (c == '[')
                return ParseArray(s, ref index);
            if (c == '"')
                return ParseString(s, ref index);
            if (c == 't' && MatchLiteral(s, index, "true"))
            {
                index += 4;
                return true;
            }
            if (c == 'f' && MatchLiteral(s, index, "false"))
            {
                index += 5;
                return false;
            }
            if (c == 'n' && MatchLiteral(s, index, "null"))
            {
                index += 4;
                return null;
            }
            if (c == '-' || (c >= '0' && c <= '9'))
                return ParseNumber(s, ref index);

            return null;
        }

        private static Dictionary<string, object> ParseObject(string s, ref int index)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            index++; // skip '{'

            while (index < s.Length)
            {
                SkipWhitespace(s, ref index);
                if (index >= s.Length)
                    break;

                if (s[index] == '}')
                {
                    index++;
                    return dict;
                }

                if (s[index] == ',')
                {
                    index++;
                    continue;
                }

                if (s[index] != '"')
                    break;

                string key = ParseString(s, ref index);
                SkipWhitespace(s, ref index);
                if (index >= s.Length || s[index] != ':')
                    break;

                index++; // skip ':'
                object val = ParseValue(s, ref index);
                dict[key] = val;
            }

            return dict;
        }

        private static List<object> ParseArray(string s, ref int index)
        {
            var list = new List<object>();
            index++; // skip '['

            while (index < s.Length)
            {
                SkipWhitespace(s, ref index);
                if (index >= s.Length)
                    break;

                if (s[index] == ']')
                {
                    index++;
                    return list;
                }

                if (s[index] == ',')
                {
                    index++;
                    continue;
                }

                list.Add(ParseValue(s, ref index));
            }

            return list;
        }

        private static string ParseString(string s, ref int index)
        {
            var sb = new StringBuilder();
            index++; // skip opening '"'

            while (index < s.Length)
            {
                char c = s[index++];
                if (c == '"')
                    break;

                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (index >= s.Length)
                    break;

                char esc = s[index++];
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
                        if (index + 4 <= s.Length)
                        {
                            string hex = s.Substring(index, 4);
                            int code;
                            if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                sb.Append((char)code);
                            index += 4;
                        }
                        break;
                    default:
                        sb.Append(esc);
                        break;
                }
            }

            return sb.ToString();
        }

        private static object ParseNumber(string s, ref int index)
        {
            int start = index;
            bool isFloat = false;
            while (index < s.Length)
            {
                char c = s[index];
                if ((c >= '0' && c <= '9') || c == '-')
                {
                    index++;
                }
                else if (c == '.' || c == 'e' || c == 'E' || c == '+')
                {
                    isFloat = true;
                    index++;
                }
                else
                {
                    break;
                }
            }

            string token = s.Substring(start, index - start);
            if (!isFloat)
            {
                long lval;
                if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out lval))
                    return lval;
            }

            double dval;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out dval))
                return dval;

            return 0L;
        }

        private static void SkipWhitespace(string s, ref int index)
        {
            while (index < s.Length)
            {
                char c = s[index];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    index++;
                else
                    break;
            }
        }

        private static bool MatchLiteral(string s, int index, string literal)
        {
            if (index + literal.Length > s.Length)
                return false;
            for (int i = 0; i < literal.Length; i++)
            {
                if (s[index + i] != literal[i])
                    return false;
            }
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Apsil.Agent.Common
{
    public static partial class JsonUtil
    {
        private sealed class Parser
        {
            private const int MaxDepth = 64;
            private readonly string _s;
            private int _pos;
            private int _depth;

            public Parser(string s)
            {
                _s = s;
                _pos = 0;
            }

            public int Position { get { return _pos; } }
            public bool End { get { return _pos >= _s.Length; } }

            public void SkipWhitespace()
            {
                while (_pos < _s.Length)
                {
                    char c = _s[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') _pos++;
                    else break;
                }
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _s.Length) throw new FormatException("Unexpected end of JSON input.");
                char c = _s[_pos];
                if (c == '{') return ParseObjectInternal();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't') return ParseLiteral("true", true);
                if (c == 'f') return ParseLiteral("false", false);
                if (c == 'n') return ParseLiteral("null", null);
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                throw new FormatException("Unexpected character '" + c + "' at position " + _pos);
            }

            private object ParseLiteral(string literal, object value)
            {
                if (_pos + literal.Length > _s.Length || string.CompareOrdinal(_s, _pos, literal, 0, literal.Length) != 0)
                    throw new FormatException("Invalid JSON literal at position " + _pos);
                _pos += literal.Length;
                return value;
            }

            private Dictionary<string, object> ParseObjectInternal()
            {
                if (++_depth > MaxDepth) throw new FormatException("JSON nesting depth exceeds maximum allowed (64).");
                try
                {
                    _pos++;
                    Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
                    SkipWhitespace();
                    if (_pos < _s.Length && _s[_pos] == '}') { _pos++; return dict; }

                    while (true)
                    {
                        SkipWhitespace();
                        if (_pos >= _s.Length || _s[_pos] != '"')
                            throw new FormatException("Expected property name string at position " + _pos);
                        string key = ParseString();
                        SkipWhitespace();
                        if (_pos >= _s.Length || _s[_pos] != ':')
                            throw new FormatException("Expected ':' after property name at position " + _pos);
                        _pos++;
                        dict[key] = ParseValue();
                        SkipWhitespace();
                        if (_pos >= _s.Length) throw new FormatException("Unterminated JSON object.");
                        if (_s[_pos] == '}') { _pos++; return dict; }
                        if (_s[_pos] != ',') throw new FormatException("Expected ',' or '}' in JSON object at position " + _pos);
                        _pos++;
                    }
                }
                finally
                {
                    _depth--;
                }
            }

            private List<object> ParseArray()
            {
                if (++_depth > MaxDepth) throw new FormatException("JSON nesting depth exceeds maximum allowed (64).");
                try
                {
                    _pos++;
                    List<object> list = new List<object>();
                    SkipWhitespace();
                    if (_pos < _s.Length && _s[_pos] == ']') { _pos++; return list; }

                    while (true)
                    {
                        list.Add(ParseValue());
                        SkipWhitespace();
                        if (_pos >= _s.Length) throw new FormatException("Unterminated JSON array.");
                        if (_s[_pos] == ']') { _pos++; return list; }
                        if (_s[_pos] != ',') throw new FormatException("Expected ',' or ']' in JSON array at position " + _pos);
                        _pos++;
                    }
                }
                finally
                {
                    _depth--;
                }
            }

            private string ParseString()
            {
                _pos++;
                StringBuilder sb = new StringBuilder();
                while (_pos < _s.Length)
                {
                    char c = _s[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (_pos >= _s.Length) throw new FormatException("Unterminated escape sequence in JSON string.");
                        char esc = _s[_pos++];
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
                                if (_pos + 4 > _s.Length) throw new FormatException("Incomplete \\uXXXX escape at position " + _pos);
                                int code = ParseHex4(_s, _pos);
                                _pos += 4;
                                char uc = (char)code;
                                if (char.IsHighSurrogate(uc) && _pos + 6 <= _s.Length && _s[_pos] == '\\' && _s[_pos + 1] == 'u')
                                {
                                    int low = ParseHex4(_s, _pos + 2);
                                    char lc = (char)low;
                                    if (char.IsLowSurrogate(lc))
                                    {
                                        sb.Append(uc);
                                        sb.Append(lc);
                                        _pos += 6;
                                        break;
                                    }
                                }
                                sb.Append(uc);
                                break;
                            default:
                                throw new FormatException("Invalid escape '\\" + esc + "' at position " + (_pos - 1));
                        }
                    }
                    else sb.Append(c);
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private static int ParseHex4(string s, int offset)
            {
                int val = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = s[offset + i];
                    int d;
                    if (c >= '0' && c <= '9') d = c - '0';
                    else if (c >= 'a' && c <= 'f') d = 10 + (c - 'a');
                    else if (c >= 'A' && c <= 'F') d = 10 + (c - 'A');
                    else throw new FormatException("Invalid hex digit '" + c + "' in unicode escape.");
                    val = (val << 4) | d;
                }
                return val;
            }

            private object ParseNumber()
            {
                int start = _pos;
                bool isFloat = false;
                if (_s[_pos] == '-') _pos++;
                if (_pos >= _s.Length || _s[_pos] < '0' || _s[_pos] > '9')
                    throw new FormatException("Invalid JSON number at position " + start);
                if (_s[_pos] == '0') _pos++;
                else while (_pos < _s.Length && _s[_pos] >= '0' && _s[_pos] <= '9') _pos++;

                if (_pos < _s.Length && _s[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (_pos >= _s.Length || _s[_pos] < '0' || _s[_pos] > '9')
                        throw new FormatException("Invalid fractional JSON number at position " + start);
                    while (_pos < _s.Length && _s[_pos] >= '0' && _s[_pos] <= '9') _pos++;
                }

                if (_pos < _s.Length && (_s[_pos] == 'e' || _s[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _s.Length && (_s[_pos] == '+' || _s[_pos] == '-')) _pos++;
                    if (_pos >= _s.Length || _s[_pos] < '0' || _s[_pos] > '9')
                        throw new FormatException("Invalid exponent in JSON number at position " + start);
                    while (_pos < _s.Length && _s[_pos] >= '0' && _s[_pos] <= '9') _pos++;
                }

                string token = _s.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long l;
                    if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
                    ulong u;
                    if (ulong.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out u)) return u;
                }
                double d;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                throw new FormatException("Invalid numeric value '" + token + "' at position " + start);
            }
        }
    }
}

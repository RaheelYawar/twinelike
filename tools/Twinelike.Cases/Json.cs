using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Twinelike.Cases
{
  /// <summary>
  /// The JSON the bench's files use, read into a tree and written from plain
  /// collections. Hand-written because the serializers .NET and Unity have
  /// either use reflection, which trimming breaks, or can't read these shapes.
  /// A string keeps a lone surrogate, as JavaScript's JSON does.
  /// </summary>
  public sealed class Json
  {
    private static readonly Json Missing = new Json();
    private static readonly List<Json> NoItems = new List<Json>();
    private static readonly List<KeyValuePair<string, Json>> NoMembers = new List<KeyValuePair<string, Json>>();

    private List<Json> _items;
    private List<KeyValuePair<string, Json>> _members;

    /// <summary>The string, or null when this isn't one.</summary>
    public string Text { get; private set; }

    /// <summary>The number, or 0 when this isn't one.</summary>
    public double Number { get; private set; }

    /// <summary>True for <c>true</c> alone.</summary>
    public bool IsTrue { get; private set; }

    /// <summary>False for a member or item that isn't there.</summary>
    public bool Exists => !ReferenceEquals(this, Missing);

    /// <summary>An array's items in order. Empty for anything else.</summary>
    public IReadOnlyList<Json> Items => _items ?? NoItems;

    /// <summary>An object's members in order. Empty for anything else.</summary>
    public IReadOnlyList<KeyValuePair<string, Json>> Members => _members ?? NoMembers;

    /// <summary>The member called <paramref name="name"/>, or one that doesn't exist.</summary>
    public Json this[string name]
    {
      get
      {
        foreach (var member in Members)
          if (member.Key == name) return member.Value;
        return Missing;
      }
    }

    public static Json Parse(string source)
    {
      int at = source.Length > 0 && source[0] == '\uFEFF' ? 1 : 0;
      var value = ReadValue(source, ref at);
      SkipSpace(source, ref at);
      if (at != source.Length) throw Wrong(source, at);
      return value;
    }

    private static Json ReadValue(string s, ref int at)
    {
      SkipSpace(s, ref at);
      if (at >= s.Length) throw Wrong(s, at);
      switch (s[at])
      {
        case '{':
          var members = new List<KeyValuePair<string, Json>>();
          at++;
          while (!Closes(s, ref at, '}', members.Count > 0))
          {
            SkipSpace(s, ref at);
            string name = ReadString(s, ref at);
            SkipSpace(s, ref at);
            Expect(s, ref at, ":");
            members.Add(new KeyValuePair<string, Json>(name, ReadValue(s, ref at)));
          }
          return new Json { _members = members };
        case '[':
          var items = new List<Json>();
          at++;
          while (!Closes(s, ref at, ']', items.Count > 0)) items.Add(ReadValue(s, ref at));
          return new Json { _items = items };
        case '"':
          return new Json { Text = ReadString(s, ref at) };
        case 't':
          Expect(s, ref at, "true");
          return new Json { IsTrue = true };
        case 'f':
          Expect(s, ref at, "false");
          return new Json();
        case 'n':
          Expect(s, ref at, "null");
          return new Json();
        default:
          int start = at;
          while (at < s.Length && (char.IsDigit(s[at]) || "+-.eE".IndexOf(s[at]) >= 0)) at++;
          if (!double.TryParse(s.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) throw Wrong(s, start);
          return new Json { Number = number };
      }
    }

    /// <summary>Steps past the closing bracket, or past the comma before the next item.</summary>
    private static bool Closes(string s, ref int at, char bracket, bool hasItems)
    {
      SkipSpace(s, ref at);
      if (at < s.Length && s[at] == bracket) { at++; return true; }
      if (hasItems) Expect(s, ref at, ",");
      return false;
    }

    private static string ReadString(string s, ref int at)
    {
      Expect(s, ref at, "\"");
      var sb = new StringBuilder();
      while (true)
      {
        if (at >= s.Length) throw Wrong(s, at);
        char c = s[at++];
        if (c == '"') return sb.ToString();
        if (c != '\\') { sb.Append(c); continue; }
        if (at >= s.Length) throw Wrong(s, at);
        char escape = s[at++];
        if (escape == 'u')
        {
          if (at + 4 > s.Length || !ushort.TryParse(s.Substring(at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort unit)) throw Wrong(s, at);
          sb.Append((char)unit);
          at += 4;
          continue;
        }
        int known = "\"\\/bfnrt".IndexOf(escape);
        if (known < 0) throw Wrong(s, at);
        sb.Append("\"\\/\b\f\n\r\t"[known]);
      }
    }

    private static void SkipSpace(string s, ref int at)
    {
      while (at < s.Length && (s[at] == ' ' || s[at] == '\n' || s[at] == '\r' || s[at] == '\t')) at++;
    }

    private static void Expect(string s, ref int at, string text)
    {
      if (string.CompareOrdinal(s, at, text, 0, text.Length) != 0) throw Wrong(s, at);
      at += text.Length;
    }

    private static FormatException Wrong(string s, int at) => new FormatException("This isn't JSON at character " + at + " of " + s.Length + ".");

    /// <summary>Writes null, strings, booleans, ints, longs, doubles, dictionaries with string keys, and lists of these.</summary>
    public static string Write(object value)
    {
      var sb = new StringBuilder();
      Write(sb, value);
      return sb.ToString();
    }

    private static void Write(StringBuilder sb, object value)
    {
      switch (value)
      {
        case null: sb.Append("null"); break;
        case string text: WriteString(sb, text); break;
        case bool truth: sb.Append(truth ? "true" : "false"); break;
        case int number: sb.Append(number.ToString(CultureInfo.InvariantCulture)); break;
        case long number: sb.Append(number.ToString(CultureInfo.InvariantCulture)); break;
        case double number: sb.Append(number.ToString("R", CultureInfo.InvariantCulture)); break;
        case IDictionary members:
          sb.Append('{');
          bool firstMember = true;
          foreach (DictionaryEntry member in members)
          {
            if (!firstMember) sb.Append(',');
            firstMember = false;
            WriteString(sb, (string)member.Key);
            sb.Append(':');
            Write(sb, member.Value);
          }
          sb.Append('}');
          break;
        case IEnumerable items:
          sb.Append('[');
          bool firstItem = true;
          foreach (object item in items)
          {
            if (!firstItem) sb.Append(',');
            firstItem = false;
            Write(sb, item);
          }
          sb.Append(']');
          break;
        default: throw new ArgumentException("Json.Write can't write a " + value.GetType().Name + ".");
      }
    }

    private static void WriteString(StringBuilder sb, string text)
    {
      sb.Append('"');
      for (int i = 0; i < text.Length; i++)
      {
        char c = text[i];
        bool paired = char.IsHighSurrogate(c) ? i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) : char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[i - 1]);
        if (c == '"' || c == '\\') sb.Append('\\').Append(c);
        else if (c < ' ' || (char.IsSurrogate(c) && !paired)) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
        else sb.Append(c);
      }
      sb.Append('"');
    }
  }
}

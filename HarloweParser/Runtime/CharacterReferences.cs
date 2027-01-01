using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Decodes character references such as <c>&amp;amp;</c> in text as a
  /// browser's HTML parser does, since Harlowe hands each piece of a passage to
  /// one. It follows the HTML Standard's tokenizer for text: a name is the
  /// longest one in the standard's table that the text continues with, so a
  /// legacy name such as <c>&amp;amp</c> or <c>&amp;not</c> needs no semicolon
  /// (<c>&amp;notit;</c> gives <c>¬it;</c>), and a number may leave its
  /// semicolon off too. A number of 0, a surrogate or one past U+10FFFF gives
  /// U+FFFD, and one from 0x80 to 0x9F the character Windows-1252 has there,
  /// where it has one. Anything else is left as written. A host reading
  /// the HTML a passage sends can decode attribute values with
  /// <see cref="DecodeAttribute"/>.
  ///
  /// <para>
  /// Twinelike decodes the text it sends this way, with one exception that
  /// Harlowe has: it renders the passage, each hook's contents and each
  /// printed string as a piece of HTML through jQuery, which takes one with no
  /// <c>&lt;</c> and nothing matching <c>&amp;#?\w+;</c> as text without
  /// parsing it (its <c>rhtml</c> test in <c>buildFragment</c>). So in a piece
  /// that's only text, with no line break, which Harlowe makes a
  /// <c>&lt;br&gt;</c>, a reference without its semicolon is left as written.
  /// </para>
  /// </summary>
  public static class CharacterReferences
  {
    /// <summary>Text with each character reference in it decoded, as a browser decodes text between tags.</summary>
    public static string Decode(string text)
    {
      if (text == null) throw new ArgumentNullException(nameof(text));
      return DecodeAll(text, false);
    }

    /// <summary>
    /// An attribute's value with each character reference in it decoded, as a
    /// browser decodes one: as <see cref="Decode"/> does, except that a name
    /// without its semicolon followed by <c>=</c> or a letter or digit is left
    /// as written, so <c>href="?a=1&amp;copy=2"</c> keeps its <c>&amp;copy</c>.
    /// </summary>
    public static string DecodeAttribute(string value)
    {
      if (value == null) throw new ArgumentNullException(nameof(value));
      return DecodeAll(value, true);
    }

    /// <summary>As <see cref="Decode"/>, giving null for null.</summary>
    internal static string DecodeText(string text) => text == null ? null : DecodeAll(text, false);

    private static string DecodeAll(string text, bool attribute)
    {
      if (text.Length == 0 || text.IndexOf('&') < 0) return text;
      var sb = new StringBuilder(text.Length);
      int copied = 0;
      for (int i = 0; i < text.Length; i++)
      {
        if (text[i] != '&') continue;
        int end;
        string decoded = DecodeAt(text, i, attribute, out end);
        if (decoded == null) continue;
        sb.Append(text, copied, i - copied).Append(decoded);
        copied = end;
        i = end - 1;
      }
      if (copied == 0) return text;
      return sb.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>
    /// A whole piece of text as Harlowe shows it: decoded, unless it has no
    /// line break, no <c>&lt;</c> and nothing matching <c>&amp;#?\w+;</c>.
    /// </summary>
    internal static string DecodePiece(string text) => MarksHtml(text) ? DecodeAll(text, false) : text;

    /// <summary>
    /// The few references reference's <c>unescape()</c> (<c>ts/utils.ts</c>)
    /// decodes in a link's target before rendering it, so one of those written
    /// there decodes twice: <c>&amp;amp;lt;</c> gives <c>&lt;</c>. Its table
    /// leaves out <c>&amp;#96;</c>, which 3.3.9 turns into the word "undefined",
    /// so no such link works there. This gives the backtick it stands for.
    /// </summary>
    internal static string Unescape(string text)
    {
      if (text == null || text.IndexOf('&') < 0) return text;
      var sb = new StringBuilder(text.Length);
      for (int i = 0; i < text.Length; i++)
      {
        int k = 0;
        if (text[i] == '&')
          while (k < Unescaped.Length && string.CompareOrdinal(text, i, Unescaped[k], 0, Unescaped[k].Length) != 0) k += 2;
        if (text[i] != '&' || k >= Unescaped.Length)
        {
          sb.Append(text[i]);
          continue;
        }
        sb.Append(Unescaped[k + 1]);
        i += Unescaped[k].Length - 1;
      }
      return sb.ToString();
    }

    private static readonly string[] Unescaped =
    {
      "&amp;", "&", "&lt;", "<", "&gt;", ">", "&quot;", "\"", "&#39;", "'", "&#96;", "`", "&nbsp;", "\u00A0", "&zwnj;", "\u200C",
    };

    /// <summary>
    /// True when jQuery would parse <paramref name="text"/>, a piece of only
    /// text, as HTML: it holds a line break, which Harlowe renders as
    /// <c>&lt;br&gt;</c>, a <c>&lt;</c>, or a match of <c>&amp;#?\w+;</c>.
    /// </summary>
    internal static bool MarksHtml(string text)
    {
      if (string.IsNullOrEmpty(text)) return false;
      for (int i = 0; i < text.Length; i++)
      {
        char c = text[i];
        if (c == '\n' || c == '<') return true;
        if (c != '&') continue;
        int j = i + 1;
        if (j < text.Length && text[j] == '#') j++;
        int word = j;
        while (j < text.Length && IsWordChar(text[j])) j++;
        if (j > word && j < text.Length && text[j] == ';') return true;
      }
      return false;
    }

    /// <summary>
    /// The characters the reference at <paramref name="amp"/>, an
    /// <c>&amp;</c>, stands for, with <paramref name="end"/> just after it, or
    /// null when none starts there.
    /// </summary>
    private static string DecodeAt(string text, int amp, bool attribute, out int end)
    {
      end = amp;
      int i = amp + 1;
      if (i >= text.Length) return null;
      if (text[i] == '#') return DecodeNumber(text, i + 1, out end);
      if (!IsAsciiAlphanumeric(text[i])) return null;

      int run = i;
      while (run < text.Length && run - i <= CharacterReferenceTable.LongestName && IsAsciiAlphanumeric(text[run])) run++;
      string found;
      if (run < text.Length && text[run] == ';' && Names.TryGetValue(text.Substring(i, run - i), out found))
      {
        end = run + 1;
        return found;
      }
      for (int length = Math.Min(run - i, CharacterReferenceTable.LongestLegacyName); length > 0; length--)
      {
        string name = text.Substring(i, length);
        if (!LegacyNames.Contains(name)) continue;
        int after = i + length;
        if (attribute && after < text.Length && (text[after] == '=' || IsAsciiAlphanumeric(text[after]))) return null;
        end = after;
        return Names[name];
      }
      return null;
    }

    /// <summary>The number from <paramref name="start"/>, just after <c>&amp;#</c>, in decimal or after an <c>x</c> in hexadecimal.</summary>
    private static string DecodeNumber(string text, int start, out int end)
    {
      end = start;
      int i = start;
      bool hex = i < text.Length && (text[i] == 'x' || text[i] == 'X');
      if (hex) i++;
      int digits = i;
      long value = 0;
      while (i < text.Length)
      {
        int digit = DigitValue(text[i], hex);
        if (digit < 0) break;
        value = value * (hex ? 16 : 10) + digit;
        // Past U+10FFFF it's replaced whatever it is, so it needn't grow.
        if (value > 0x10FFFF) value = 0x110000;
        i++;
      }
      if (i == digits) return null;
      if (i < text.Length && text[i] == ';') i++;
      end = i;
      return CodePointFor(value);
    }

    private static string CodePointFor(long value)
    {
      if (value == 0 || value > 0x10FFFF || (value >= 0xD800 && value <= 0xDFFF)) return "�";
      if (value >= 0x80 && value <= 0x9F)
      {
        var c1 = CharacterReferenceTable.C1;
        for (int k = 0; k < c1.Length; k += 2)
          if (c1[k] == value) return char.ConvertFromUtf32(c1[k + 1]);
      }
      return char.ConvertFromUtf32((int)value);
    }

    private static int DigitValue(char c, bool hex)
    {
      if (c >= '0' && c <= '9') return c - '0';
      if (!hex) return -1;
      if (c >= 'a' && c <= 'f') return c - 'a' + 10;
      if (c >= 'A' && c <= 'F') return c - 'A' + 10;
      return -1;
    }

    private static bool IsAsciiAlphanumeric(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');

    // JavaScript's \w.
    private static bool IsWordChar(char c) => IsAsciiAlphanumeric(c) || c == '_';

    // Built when the first reference is decoded: most stories have none.
    private static Dictionary<string, string> Names => Tables.Names;

    private static HashSet<string> LegacyNames => Tables.Legacy;

    private static class Tables
    {
      public static readonly Dictionary<string, string> Names = BuildNames();
      public static readonly HashSet<string> Legacy = new HashSet<string>(CharacterReferenceTable.Legacy);

      private static Dictionary<string, string> BuildNames()
      {
        var named = CharacterReferenceTable.Named;
        var names = new Dictionary<string, string>(named.Length / 2);
        for (int i = 0; i < named.Length; i += 2) names[named[i]] = named[i + 1];
        return names;
      }
    }
  }
}

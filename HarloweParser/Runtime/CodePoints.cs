using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Unicode code-point helpers for the code-point string model reference
  /// Harlowe uses (JS <c>[...str]</c>): a surrogate-pair (astral) character is
  /// one position, not two. Shared by <see cref="ExpressionEvaluator"/>'s string
  /// length/indexing and the string-utility macros (<c>(substring:)</c>,
  /// <c>(str-reversed:)</c>, <c>(upperfirst:)</c>/<c>(lowerfirst:)</c>) so the
  /// counting/splitting logic lives in one place.
  /// </summary>
  internal static class CodePoints
  {
    /// <summary>Counts Unicode code points (surrogate pairs as one).</summary>
    public static int Count(string s)
    {
      if (string.IsNullOrEmpty(s)) return 0;
      int count = 0;
      for (int p = 0; p < s.Length; p++)
      {
        if (char.IsHighSurrogate(s[p]) && p + 1 < s.Length && char.IsLowSurrogate(s[p + 1])) p++;
        count++;
      }
      return count;
    }

    /// <summary>The first <paramref name="count"/> code points, or all of them if there are fewer.</summary>
    public static string First(string s, int count)
    {
      int end = 0;
      for (; count > 0 && end < s.Length; count--)
        end += char.IsHighSurrogate(s[end]) && end + 1 < s.Length && char.IsLowSurrogate(s[end + 1]) ? 2 : 1;
      return s.Substring(0, end);
    }

    /// <summary>
    /// Splits <paramref name="s"/> into a list of single-code-point strings —
    /// each entry is one character (a surrogate pair stays a single two-char
    /// entry). A lone surrogate is kept as its own one-char entry.
    /// </summary>
    public static List<string> Split(string s)
    {
      if (string.IsNullOrEmpty(s)) return new List<string>();
      var list = new List<string>(s.Length);
      for (int p = 0; p < s.Length; p++)
      {
        bool pair = char.IsHighSurrogate(s[p]) && p + 1 < s.Length && char.IsLowSurrogate(s[p + 1]);
        list.Add(pair ? s.Substring(p, 2) : s[p].ToString());
        if (pair) p++;
      }
      return list;
    }

    /// <summary>
    /// Reference's <c>realWhitespace</c> class in <c>ts/utils.ts</c>: "all forms
    /// of Unicode 6 whitespace ... except Ogham space mark" - space, the five
    /// ASCII whitespace controls, U+00A0, U+2000 through U+200A, U+2028, U+2029,
    /// U+202F, U+205F, U+3000. Spelled out rather than deferring to
    /// <see cref="char.IsWhiteSpace(char)"/>, which also accepts U+1680 OGHAM SPACE
    /// MARK and U+0085 NEL.
    ///
    /// <para>The exotic code points are compared as numbers, not char literals:
    /// U+2028 and U+2029 are line terminators to the C# lexer, so writing them
    /// literally would truncate this file.</para>
    ///
    /// <para>Shared by the <c>whitespace</c> datatype and <c>(words:)</c>, the
    /// two places reference consults this class, so the two can't drift.</para>
    /// </summary>
    public static bool IsRealWhitespace(char c)
    {
      if (c == ' ' || c == '\n' || c == '\r' || c == '\f' || c == '\t' || c == '\v') return true;
      int u = c;
      return u == 0x00a0 || (u >= 0x2000 && u <= 0x200a)
        || u == 0x2028 || u == 0x2029 || u == 0x202f || u == 0x205f || u == 0x3000;
    }

    /// <summary>
    /// Reference's <c>anyCasedLetter</c> class in <c>ts/utils.ts</c>: the code
    /// units whose lower and upper forms differ from each other. Reference
    /// materialises the class by scanning the BMP ("any character in the Basic
    /// Multilingual Plane which doesn't round-trip"), which is the same test
    /// applied per unit.
    /// </summary>
    internal static bool IsCased(char c) => char.ToLowerInvariant(c) != char.ToUpperInvariant(c);

    /// <summary>
    /// Reference's <c>anyRealLetter</c> class in <c>ts/utils.ts</c> — ASCII
    /// alphanumerics, the Latin-1/Latin-Extended-A ranges it names (U+00C0
    /// through U+00FF, and the four Hungarian double-acute letters U+0150,
    /// U+0151, U+0170, U+0171), and the surrogate range U+D800 through U+DFFF.
    ///
    /// <para>That last range is why this takes a single code <em>unit</em>: it
    /// lets a lone (unpaired) surrogate match, but it does <em>not</em> make an
    /// astral character alphanumeric, because the anchors in reference's
    /// unflagged <c>^[…]$</c> reject the two-unit sequence a paired surrogate
    /// forms. Kept faithful in both directions.</para>
    /// </summary>
    internal static bool IsRealLetter(char c)
      => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')
        || (c >= 0x00c0 && c <= 0x00ff)
        || c == 0x0150 || c == 0x0151 || c == 0x0170 || c == 0x0171
        || (c >= 0xd800 && c <= 0xdfff);

    /// <summary>
    /// Returns <paramref name="s"/> with the code point at 1-based
    /// <paramref name="index"/> replaced by <paramref name="replacement"/>
    /// (which may be any length — the caller enforces Harlowe's
    /// one-code-point rule for single-position assignment). Used by property
    /// assignment's string-character writes. Callers bounds-check first; an
    /// out-of-range index returns <paramref name="s"/> unchanged rather than
    /// throwing, per the runtime's no-throw policy.
    /// </summary>
    public static string ReplaceAt(string s, int index, string replacement)
    {
      if (string.IsNullOrEmpty(s)) return s;
      int seen = 0;
      for (int p = 0; p < s.Length; p++)
      {
        bool pair = char.IsHighSurrogate(s[p]) && p + 1 < s.Length && char.IsLowSurrogate(s[p + 1]);
        if (++seen == index)
          return s.Substring(0, p) + replacement + s.Substring(p + (pair ? 2 : 1));
        if (pair) p++;
      }
      return s;
    }
  }
}

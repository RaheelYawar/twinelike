namespace Harlowe
{
  /// <summary>
  /// Parses an ordinal accessor name (<c>last</c>, <c>1st</c>, <c>2nd</c>,
  /// <c>2ndlast</c>, …) into a 1-based index and a from-the-end flag, and a
  /// range name (<c>1stto3rd</c>, <c>2ndlasttolast</c>, …) into its two
  /// positions. The <c>st</c>/<c>nd</c>/<c>rd</c>/<c>th</c> suffix is decorative —
  /// <c>2st</c> and <c>1nd</c> still parse — and any letter case is accepted,
  /// as reference's case-insensitive patterns in
  /// <c>ts/internaltypes/varref.ts</c> do (<c>1ST</c>, <c>2ndLast</c>,
  /// <c>1stTo5th</c>), except that the bare <c>last</c>, which reference
  /// compares exactly, must be lower case.
  /// </summary>
  internal static class Ordinals
  {
    /// <summary>
    /// Recognised forms: <c>last</c> (index=1, fromEnd=true), <c>Nth</c>
    /// (forward indexing), and <c>Nthlast</c> (back-anchored). Returns false
    /// for any other name so the caller can report an unknown property.
    /// </summary>
    public static bool TryParse(string name, out int index, out bool fromEnd)
    {
      index = 0;
      fromEnd = false;
      if (string.IsNullOrEmpty(name)) return false;
      if (name == "last") { index = 1; fromEnd = true; return true; }
      int end = ScanPosition(name, 0, allowBareLast: false, out double n, out bool last);
      if (end != name.Length) return false;
      if (n > int.MaxValue) return false;
      index = (int)n;
      fromEnd = last;
      return true;
    }

    /// <summary>
    /// Parses a range name, reference's
    /// <c>/^(?:(\d+)(?:st|[nr]d|th)(last)?|last)to(?:(\d+)(?:st|[nr]d|th)(last)?|last)$/i</c>,
    /// into the two 1-based positions reference's <c>subset()</c> receives
    /// (<c>get()</c> in <c>varref.ts</c>): a positive position counts from the
    /// start and a negative one from the end, so <c>2ndlasttolast</c> is
    /// <c>-2</c> to <c>-1</c>. The arithmetic is reference's, edge cases
    /// included: <c>0th</c> is the last position and <c>0thlast</c> the first.
    /// </summary>
    public static bool TryParseRange(string name, out double from, out double to)
    {
      from = 0;
      to = 0;
      if (string.IsNullOrEmpty(name)) return false;
      int p = ScanPosition(name, 0, allowBareLast: true, out double n1, out bool last1);
      if (p < 0 || p + 2 > name.Length || !MatchesWord(name, p, "to")) return false;
      int q = ScanPosition(name, p + 2, allowBareLast: true, out double n2, out bool last2);
      if (q != name.Length) return false;
      from = SubsetPosition(n1, last1);
      to = SubsetPosition(n2, last2);
      return true;
    }

    /// <summary>
    /// The name of a whole position counted from 1, or from the end when
    /// negative: <c>1st</c>, <c>2ndlast</c>, <c>last</c>. Null for one that has
    /// no name.
    /// </summary>
    internal static string NameOf(double position)
    {
      double n = System.Math.Abs(position);
      if (n < 1 || n > int.MaxValue || n != System.Math.Floor(n)) return null;
      if (position == -1) return "last";
      int whole = (int)n;
      return whole.ToString(System.Globalization.CultureInfo.InvariantCulture) + SuffixOf(whole) + (position < 0 ? "last" : string.Empty);
    }

    /// <summary>The <c>st</c>, <c>nd</c>, <c>rd</c> or <c>th</c> after <paramref name="n"/>.</summary>
    internal static string SuffixOf(int n)
    {
      int hundreds = n % 100;
      if (hundreds >= 11 && hundreds <= 13) return "th";
      switch (n % 10)
      {
        case 1: return "st";
        case 2: return "nd";
        case 3: return "rd";
        default: return "th";
      }
    }

    /// <summary>
    /// The length of a range name at the start of <paramref name="text"/>
    /// from <paramref name="start"/>, or 0 when none starts there. Used by the
    /// tokenizer, which must keep a digit-led range together as one name.
    /// </summary>
    internal static int RangeLength(string text, int start)
    {
      int p = ScanPosition(text, start, allowBareLast: true, out _, out _);
      if (p < 0 || p + 2 > text.Length || !MatchesWord(text, p, "to")) return 0;
      int q = ScanPosition(text, p + 2, allowBareLast: true, out _, out _);
      return q < 0 ? 0 : q - start;
    }

    /// <summary>
    /// The length of one ordinal, <c>\d+(st|nd|rd|th)(last)?</c> in any case,
    /// at <paramref name="start"/>, or 0 when none starts there.
    /// </summary>
    internal static int OrdinalLength(string text, int start)
    {
      int p = ScanPosition(text, start, allowBareLast: false, out _, out _);
      return p < 0 ? 0 : p - start;
    }

    /// <summary>
    /// Reference's compiled index (<c>first = firstNeg ? -first : +first - 1</c>,
    /// with a bare <c>last</c> as -1) turned back into <c>subset()</c>'s
    /// 1-based position by <c>get()</c>'s <c>first + +(first &gt;= 0)</c>.
    /// </summary>
    private static double SubsetPosition(double n, bool fromEnd)
    {
      double compiled = fromEnd ? -n : n - 1;
      return compiled >= 0 ? compiled + 1 : compiled;
    }

    /// <summary>
    /// Scans one position at <paramref name="start"/>: digits, a two-letter
    /// suffix and an optional <c>last</c>, or, when
    /// <paramref name="allowBareLast"/>, the word <c>last</c> alone (n=1,
    /// fromEnd). Returns the index just past it, or -1.
    /// </summary>
    private static int ScanPosition(string s, int start, bool allowBareLast, out double n, out bool fromEnd)
    {
      n = 0;
      fromEnd = false;
      if (start >= s.Length) return -1;
      if (allowBareLast && MatchesWord(s, start, "last"))
      {
        n = 1;
        fromEnd = true;
        return start + 4;
      }
      int p = start;
      while (p < s.Length && s[p] >= '0' && s[p] <= '9') p++;
      if (p == start || p + 2 > s.Length) return -1;
      if (!IsSuffix(char.ToLowerInvariant(s[p]), char.ToLowerInvariant(s[p + 1]))) return -1;
      // Only digits are left to fail on, so a failure is a number too large
      // for a double, which .NET Framework refuses and newer runtimes read as
      // Infinity, as JavaScript does.
      if (!double.TryParse(s.Substring(start, p - start), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out n))
        n = double.PositiveInfinity;
      p += 2;
      if (MatchesWord(s, p, "last"))
      {
        fromEnd = true;
        p += 4;
      }
      return p;
    }

    /// <summary>Reference's <c>(?:st|[nr]d|th)</c>.</summary>
    private static bool IsSuffix(char a, char b)
      => (a == 's' && b == 't') || ((a == 'n' || a == 'r') && b == 'd') || (a == 't' && b == 'h');

    /// <summary>True when <paramref name="word"/> (lower case) appears at <paramref name="at"/> in any case.</summary>
    private static bool MatchesWord(string s, int at, string word)
    {
      if (at < 0 || at + word.Length > s.Length) return false;
      for (int i = 0; i < word.Length; i++)
        if (char.ToLowerInvariant(s[at + i]) != word[i]) return false;
      return true;
    }
  }
}

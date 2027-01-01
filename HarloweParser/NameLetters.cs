namespace Harlowe
{
  /// <summary>
  /// What a name is made of, as in reference's <c>ts/markup/patterns.ts</c>.
  /// It's narrower than Unicode's letters, and that shows in prose: with a
  /// Cyrillic ending written straight after <c>$name</c>, the variable is
  /// <c>name</c> and the ending is text. Written with numeric code points so
  /// nothing here depends on the file's encoding.
  /// </summary>
  internal static class NameLetters
  {
    /// <summary>The JavaScript <c>\w</c> class: an ASCII letter, a digit or an underscore.</summary>
    public static bool IsWord(char c)
      => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';

    /// <summary>
    /// <c>anyLetterStrict</c>, which names of variables and data are made of:
    /// word characters, the Latin-1 letters with the multiplication and division
    /// signs among them, four Hungarian letters, and any surrogate, so emoji too.
    /// </summary>
    public static bool IsStrict(char c)
    {
      int u = c;
      return IsWord(c)
        || (u >= 0x00C0 && u <= 0x00FF)
        || u == 0x0150 || u == 0x0170 || u == 0x0151 || u == 0x0171
        || (u >= 0xD800 && u <= 0xDFFF);
    }

    /// <summary><c>anyLetter</c>, which hook and macro names are made of: the same and <c>-</c>.</summary>
    public static bool IsAny(char c) => c == '-' || IsStrict(c);

    /// <summary>
    /// The length of the <c>validPropertyName</c> at <paramref name="at"/>, or 0
    /// when none starts there: every strict letter in a row, one of which has to
    /// be something other than a digit or an underscore. So <c>$5a</c> is a
    /// variable and <c>$5</c> is a price.
    /// </summary>
    public static int NameLength(string text, int at)
    {
      int end = at;
      bool named = false;
      for (; end < text.Length && IsStrict(text[end]); end++)
        named |= text[end] != '_' && (text[end] < '0' || text[end] > '9');
      return named ? end - at : 0;
    }
  }
}

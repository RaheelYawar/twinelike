using System.Text.RegularExpressions;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// Harlowe's "sizing line", such as <c>"=XX="</c>, which <c>(box:)</c> takes:
  /// a run of <c>=</c>, then the characters that stand for the box, then
  /// another run of <c>=</c>, drawing the box's horizontal proportions. Mirrors
  /// <c>geomStringRegExp</c> and <c>geomParse</c> in reference's
  /// <c>ts/utils/renderutils.ts</c>, plus the rule in the <c>(box:)</c> macro
  /// that a line longer than one character must contain <c>=</c>.
  ///
  /// <para>Lengths are UTF-16 code units, JavaScript's <c>.length</c>, rather
  /// than the code points most string macros here count, so <c>"😀"</c> is two
  /// characters with no <c>=</c> and is refused, as in Harlowe 3.3.9.</para>
  /// </summary>
  internal static class SizingLine
  {
    // Reference's /^(=*)([^=]+)=*$/, ending in \z because .NET's $ also matches
    // before a final newline, which would accept "=X=\n" where JavaScript refuses it.
    private static readonly Regex Pattern = new Regex(@"^(=*)([^=]+)=*\z", RegexOptions.CultureInvariant);

    /// <summary>The message reference's box macros give for a string that isn't a sizing line.</summary>
    internal static string Requirement => "a sizing line (\"==X==\", \"==X\", \"=XXXX=\" etc.)";

    /// <summary>
    /// Parses <paramref name="line"/>. The percentages are of the container's
    /// width: the leading <c>=</c> run's share of the line, and the box
    /// characters' share. Both are computed in reference's order, so the values
    /// equal Harlowe's to the last bit. Returns false for anything that isn't
    /// a sizing line, the empty string included.
    /// </summary>
    internal static bool TryParse(string line, out double marginLeftPercent, out double sizePercent)
    {
      marginLeftPercent = 0;
      sizePercent = 0;
      if (string.IsNullOrEmpty(line)) return false;
      var match = Pattern.Match(line);
      if (!match.Success) return false;
      if (line.Length > 1 && line.IndexOf('=') < 0) return false;
      double length = line.Length;
      marginLeftPercent = match.Groups[1].Length / length * 100;
      sizePercent = match.Groups[2].Length / length * 100;
      return true;
    }
  }
}

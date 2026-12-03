namespace Harlowe
{
  /// <summary>
  /// A piece of a story's JavaScript or stylesheet, kept apart from its
  /// playable passages. Twine stores each kind in one element of its HTML; Twee
  /// writes them as passages tagged <c>script</c> or <c>stylesheet</c>, which
  /// the Twee 3 spec maps to those elements. Harlowe never sees either as a
  /// passage.
  /// </summary>
  internal sealed class CodePassage
  {
    /// <summary>JavaScript when true, CSS when false. Decided once: a Twee block tagged both counts as a script, as in Tweego.</summary>
    public bool IsScript;

    /// <summary>
    /// Read from a Twee block, and so written back unchanged. False for code
    /// taken from HTML or set through a property, which the writer names.
    /// </summary>
    public bool FromTwee;

    /// <summary>
    /// The name, tags, position and text (<see cref="HarlowePassage.RawBody"/>).
    /// Never added to the story, so setting its body never parses the code as
    /// Harlowe.
    /// </summary>
    public HarlowePassage Passage;
  }
}

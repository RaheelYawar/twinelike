namespace Harlowe.Runtime
{
  /// <summary>
  /// The layout <c>(box:)</c> gives a hook, carried on <see cref="StyleSpec.Box"/>:
  /// the hook becomes a block in the flow of the text, <see cref="WidthPercent"/>
  /// wide with <see cref="MarginLeftPercent"/> of empty space to its left, both
  /// percentages of its container's width. The container is the passage, or the
  /// hook around it. A box has 1em of padding and shows a vertical scroll bar
  /// when its text is taller than its height.
  ///
  /// <para>Immutable, with value equality, so a box can't be half set and a
  /// cloned <see cref="StyleSpec"/> can share it.</para>
  /// </summary>
  public sealed class BoxSpec
  {
    /// <summary>The box's width, as a percentage (0–100) of its container's width.</summary>
    public readonly double WidthPercent;

    /// <summary>The empty space to the box's left, as a percentage (0–100) of its container's width. Composed with buttons, a box can have a width and margin that add up to more than 100, and runs past its container, as in Harlowe: <c>(box: "X")+(button: "==X")+(button:)</c> is 100 wide with a margin of 66.7.</summary>
    public readonly double MarginLeftPercent;

    /// <summary>
    /// The box's height in lines of text, at least 1, or <c>null</c> for a box
    /// as tall as its text. Map it to your text's own line height. Harlowe's
    /// browser CSS makes it <c>1.5 × lines + 2</c> em tall.
    /// </summary>
    public readonly int? HeightLines;

    public BoxSpec(double widthPercent, double marginLeftPercent, int? heightLines)
    {
      WidthPercent = widthPercent;
      MarginLeftPercent = marginLeftPercent;
      HeightLines = heightLines;
    }

    public override bool Equals(object obj)
      => obj is BoxSpec other
        && WidthPercent.Equals(other.WidthPercent)
        && MarginLeftPercent.Equals(other.MarginLeftPercent)
        && HeightLines == other.HeightLines;

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ WidthPercent.GetHashCode();
      h = (h * 397) ^ MarginLeftPercent.GetHashCode();
      h = (h * 397) ^ HeightLines.GetHashCode();
      return h;
    }
  }
}

namespace Harlowe.Runtime
{
  /// <summary>
  /// The block a centred or justified <c>(align:)</c> gives a hook, carried on
  /// <see cref="StyleSpec.AlignBlock"/>: <see cref="WidthPercent"/> wide, with
  /// <see cref="MarginLeftPercent"/> of empty space to its left, both percentages
  /// of its container's width. The container is the passage, or the hook around
  /// it. The text is aligned within the block, by <see cref="StyleSpec.Alignment"/>.
  ///
  /// <para>Immutable, with value equality, like <see cref="BoxSpec"/>.</para>
  /// </summary>
  public sealed class AlignBlockSpec
  {
    /// <summary>The block's width, as a percentage (0–100) of its container's width. Harlowe's are 50.</summary>
    public readonly double WidthPercent;

    /// <summary>
    /// The empty space to the block's left, as a percentage (0–100) of its
    /// container's width: 25 for <c>"=&gt;&lt;="</c>, which puts the block in the
    /// middle, 17 for <c>"=&gt;&lt;=="</c>, and 0 for <c>"&lt;==&gt;"</c>.
    /// </summary>
    public readonly double MarginLeftPercent;

    public AlignBlockSpec(double widthPercent, double marginLeftPercent)
    {
      WidthPercent = widthPercent;
      MarginLeftPercent = marginLeftPercent;
    }

    public override bool Equals(object obj)
      => obj is AlignBlockSpec other
        && WidthPercent.Equals(other.WidthPercent)
        && MarginLeftPercent.Equals(other.MarginLeftPercent);

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ WidthPercent.GetHashCode();
      h = (h * 397) ^ MarginLeftPercent.GetHashCode();
      return h;
    }
  }
}

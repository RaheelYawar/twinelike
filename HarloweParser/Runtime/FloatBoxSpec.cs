namespace Harlowe.Runtime
{
  /// <summary>
  /// The layout <c>(float-box:)</c> gives a hook, carried on
  /// <see cref="StyleSpec.FloatBox"/>: a panel fixed to the window, so it stays
  /// put while the page scrolls. <see cref="LeftPercent"/> and
  /// <see cref="WidthPercent"/> are percentages of the window's width,
  /// <see cref="TopPercent"/> and <see cref="HeightPercent"/> of its height,
  /// in the order of a rectangle. A float box has 1em of padding, shows a
  /// vertical scroll bar when its text is taller than it, and is opaque:
  /// Harlowe gives it the first background colour that isn't transparent,
  /// from the layer itself outward, and black when there's none, so the text
  /// behind it doesn't show through.
  ///
  /// <para>Immutable, with value equality, like <see cref="BoxSpec"/>.</para>
  /// </summary>
  public sealed class FloatBoxSpec
  {
    /// <summary>
    /// The panel's left edge, as a percentage (0–100) of the window's width. A
    /// left margin composed with it is added, which can take it past 100, as in
    /// Harlowe: <c>(box: "==X")+(float-box: "==X", "X=")</c> gives 133.3. Beside
    /// a shudder, sway or fidget effect it's that margin alone, because those
    /// animate the panel's left edge from 0.
    /// </summary>
    public readonly double LeftPercent;

    /// <summary>The panel's top edge, as a percentage (0–100) of the window's height. Beside a rumble, buoy or fidget effect it's 0, because those animate it from there.</summary>
    public readonly double TopPercent;

    /// <summary>The panel's width, as a percentage (0–100) of the window's width.</summary>
    public readonly double WidthPercent;

    /// <summary>The panel's height, as a percentage (0–100) of the window's height.</summary>
    public readonly double HeightPercent;

    public FloatBoxSpec(double leftPercent, double topPercent, double widthPercent, double heightPercent)
    {
      LeftPercent = leftPercent;
      TopPercent = topPercent;
      WidthPercent = widthPercent;
      HeightPercent = heightPercent;
    }

    public override bool Equals(object obj)
      => obj is FloatBoxSpec other
        && LeftPercent.Equals(other.LeftPercent)
        && TopPercent.Equals(other.TopPercent)
        && WidthPercent.Equals(other.WidthPercent)
        && HeightPercent.Equals(other.HeightPercent);

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ LeftPercent.GetHashCode();
      h = (h * 397) ^ TopPercent.GetHashCode();
      h = (h * 397) ^ WidthPercent.GetHashCode();
      h = (h * 397) ^ HeightPercent.GetHashCode();
      return h;
    }
  }
}

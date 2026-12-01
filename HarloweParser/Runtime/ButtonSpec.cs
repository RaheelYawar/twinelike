namespace Harlowe.Runtime
{
  /// <summary>
  /// What <c>(button:)</c> gives a hook, carried on <see cref="StyleSpec.Button"/>:
  /// the links in it are drawn as buttons. Inside a <see cref="IRenderOutput.PushStyle"/>
  /// layer carrying a button, draw each <see cref="IRenderOutput.Link"/>, each
  /// <see cref="ILinkLabelOutput.BeginLink"/>/<see cref="ILinkLabelOutput.EndLink"/>
  /// bracket and each click region
  /// (<see cref="IRenderOutput.BeginInteractive"/>/<see cref="IRenderOutput.EndInteractive"/>
  /// with <see cref="InteractionKind.Click"/>) as a button: a block of the
  /// layer's width, with centred text and a rounded border in the link's
  /// colour. Hover regions and plain text in the layer aren't buttons. Harlowe's
  /// stylesheet draws the border 2px wide with 16px corners and pads the text
  /// 8px either side.
  ///
  /// <para>A layer can also sit inside a click region and hold its whole label.
  /// <c>(change: ?link, (button:))</c> on a <c>(link:)</c> does that, since it runs
  /// before the label becomes clickable; that region is the button too.</para>
  ///
  /// <para>Immutable, with value equality, like <see cref="BoxSpec"/>.</para>
  /// </summary>
  public sealed class ButtonSpec
  {
    /// <summary>The button's width, as a percentage (0–100) of its container's width: 100 unless a sizing line set it.</summary>
    public readonly double WidthPercent;

    /// <summary>
    /// The empty space to the button's left, as a percentage (0–100) of its
    /// container's width, or <c>null</c> when no sizing line was given, which a
    /// host treats as no margin. Kept apart from 0 so <c>(button: "X")</c> and
    /// <c>(button:)</c> compare unequal, as in Harlowe.
    /// </summary>
    public readonly double? MarginLeftPercent;

    public ButtonSpec(double widthPercent, double? marginLeftPercent)
    {
      WidthPercent = widthPercent;
      MarginLeftPercent = marginLeftPercent;
    }

    public override bool Equals(object obj)
      => obj is ButtonSpec other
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

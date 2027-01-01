namespace Harlowe.Runtime
{
  /// <summary>
  /// A column of a story's column markup, carried on <see cref="StyleSpec.Column"/>.
  /// The columns of a row stand side by side, in the order they arrive, inside a
  /// layer with <see cref="StyleSpec.ColumnCount"/>. Their margins come out of the
  /// row's width too, each column giving up room in proportion to its width, as a
  /// browser shrinks them.
  ///
  /// <para>Immutable, with value equality, like <see cref="BoxSpec"/>.</para>
  /// </summary>
  public sealed class ColumnSpec
  {
    /// <summary>The column's share of the row's width, as a percentage. A row's add up to 100.</summary>
    public readonly double WidthPercent;

    /// <summary>The empty space to the column's left, in <c>em</c>, multiples of the text's size.</summary>
    public readonly double MarginLeft;

    /// <summary>The empty space to the column's right, in <c>em</c>.</summary>
    public readonly double MarginRight;

    public ColumnSpec(double widthPercent, double marginLeft, double marginRight)
    {
      WidthPercent = widthPercent;
      MarginLeft = marginLeft;
      MarginRight = marginRight;
    }

    public override bool Equals(object obj)
      => obj is ColumnSpec other
        && WidthPercent.Equals(other.WidthPercent)
        && MarginLeft.Equals(other.MarginLeft)
        && MarginRight.Equals(other.MarginRight);

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ WidthPercent.GetHashCode();
      h = (h * 397) ^ MarginLeft.GetHashCode();
      h = (h * 397) ^ MarginRight.GetHashCode();
      return h;
    }
  }
}

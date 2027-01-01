using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// One value for each side of a hook's rectangle, such as the widths of its
  /// border. Immutable, with value equality.
  /// </summary>
  public sealed class Sides<T>
  {
    public readonly T Top;
    public readonly T Right;
    public readonly T Bottom;
    public readonly T Left;

    public Sides(T top, T right, T bottom, T left)
    {
      Top = top;
      Right = right;
      Bottom = bottom;
      Left = left;
    }

    /// <summary>
    /// One to four values as CSS reads them: the first is the top, then clockwise,
    /// and a side without one has the value across from it, or the first.
    /// </summary>
    internal static Sides<T> From(List<T> values)
    {
      T right = values.Count > 1 ? values[1] : values[0];
      return new Sides<T>(values[0], right, values.Count > 2 ? values[2] : values[0], values.Count > 3 ? values[3] : right);
    }

    public override bool Equals(object obj)
    {
      var each = EqualityComparer<T>.Default;
      return obj is Sides<T> other && each.Equals(Top, other.Top) && each.Equals(Right, other.Right)
        && each.Equals(Bottom, other.Bottom) && each.Equals(Left, other.Left);
    }

    public override int GetHashCode()
    {
      var each = EqualityComparer<T>.Default;
      int h = 17;
      h = (h * 397) ^ (Top == null ? 0 : each.GetHashCode(Top));
      h = (h * 397) ^ (Right == null ? 0 : each.GetHashCode(Right));
      h = (h * 397) ^ (Bottom == null ? 0 : each.GetHashCode(Bottom));
      h = (h * 397) ^ (Left == null ? 0 : each.GetHashCode(Left));
      return h;
    }
  }

  /// <summary>How <c>(border:)</c> draws one side, CSS's <c>border-style</c>.</summary>
  public enum BorderLine
  {
    None,
    Dotted,
    Dashed,
    Solid,
    Double,
    Groove,
    Ridge,
    Inset,
    Outset
  }

  /// <summary>The radii of <c>(corner-radius:)</c>, in CSS pixels. Immutable, with value equality.</summary>
  public sealed class CornerRadii
  {
    public readonly double TopLeft;
    public readonly double TopRight;
    public readonly double BottomRight;
    public readonly double BottomLeft;

    public CornerRadii(double topLeft, double topRight, double bottomRight, double bottomLeft)
    {
      TopLeft = topLeft;
      TopRight = topRight;
      BottomRight = bottomRight;
      BottomLeft = bottomLeft;
    }

    public override bool Equals(object obj)
      => obj is CornerRadii other && TopLeft.Equals(other.TopLeft) && TopRight.Equals(other.TopRight)
        && BottomRight.Equals(other.BottomRight) && BottomLeft.Equals(other.BottomLeft);

    public override int GetHashCode()
    {
      int h = 17;
      h = (h * 397) ^ TopLeft.GetHashCode();
      h = (h * 397) ^ TopRight.GetHashCode();
      h = (h * 397) ^ BottomRight.GetHashCode();
      h = (h * 397) ^ BottomLeft.GetHashCode();
      return h;
    }
  }

  /// <summary>What a <see cref="TextRotation"/> turns around.</summary>
  public enum RotationAxis
  {
    /// <summary>The line from left to right, <c>(text-rotate-x:)</c>: the text's top goes away from the reader.</summary>
    X,
    /// <summary>The line from top to bottom, <c>(text-rotate-y:)</c>: the text's right side goes away.</summary>
    Y,
    /// <summary>The line to the reader, <c>(text-rotate:)</c> or <c>(text-rotate-z:)</c>: the text turns clockwise on the page.</summary>
    Z
  }

  /// <summary>One <c>(text-rotate:)</c>, <c>(text-rotate-x:)</c> or <c>(text-rotate-y:)</c>. Immutable, with value equality.</summary>
  public sealed class TextRotation
  {
    public readonly RotationAxis Axis;

    /// <summary>The angle in degrees, as the author wrote it: it may be negative or more than a turn.</summary>
    public readonly double Degrees;

    public TextRotation(RotationAxis axis, double degrees)
    {
      Axis = axis;
      Degrees = degrees;
    }

    public override bool Equals(object obj) => obj is TextRotation other && Axis == other.Axis && Degrees.Equals(other.Degrees);

    public override int GetHashCode() => ((int)Axis * 397) ^ Degrees.GetHashCode();
  }
}

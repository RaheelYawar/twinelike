using System;
using System.Collections.Generic;
using System.Text;

namespace Harlowe.Runtime
{
  /// <summary>
  /// What <c>(gradient:)</c> and <c>(stripes:)</c> give, for <c>(background:)</c>
  /// and <c>(meter:)</c>: an angle from 0 to 359 and colours along it, in order
  /// (<c>ts/datatypes/gradient.ts</c>). Immutable.
  /// </summary>
  public sealed class GradientValue
  {
    private readonly double[] _places;
    private readonly ColourValue[] _colours;
    private GradientSpec _spec;

    /// <summary>A whole number of degrees from 0 to 359.</summary>
    public readonly double Angle;

    /// <summary>Whether it's from <c>(stripes:)</c>, with its places in pixels.</summary>
    public readonly bool IsStripes;

    internal GradientValue(double angle, bool isStripes, double[] places, ColourValue[] colours)
    {
      Angle = angle;
      IsStripes = isStripes;
      _places = places;
      _colours = colours;
    }

    /// <summary>It as a style holds it.</summary>
    public GradientSpec Spec
    {
      get
      {
        if (_spec != null) return _spec;
        var stops = new GradientStop[_places.Length];
        for (int i = 0; i < stops.Length; i++) stops[i] = new GradientStop(_places[i], _colours[i].ToCssString());
        return _spec = new GradientSpec(Angle, IsStripes, IsStripes, stops);
      }
    }

    /// <summary><c>angle</c>, or <c>stops</c>: an array of datamaps of a <c>percent</c>, or <c>pixels</c> for stripes, and a <c>colour</c>. Null for other names.</summary>
    internal HarloweValue GetProperty(string name)
    {
      if (name == "angle") return HarloweValue.OfNumber(Angle);
      if (name != "stops") return null;
      var stops = new List<HarloweValue>(_places.Length);
      for (int i = 0; i < _places.Length; i++)
        stops.Add(HarloweValue.OfDatamap(new Dictionary<DataName, HarloweValue>
        {
          { DataName.Of(IsStripes ? "pixels" : "percent"), HarloweValue.OfNumber(_places[i]) },
          { DataName.Of("colour"), HarloweValue.OfColour(_colours[i]) },
        }));
      return HarloweValue.OfArray(stops);
    }

    internal bool EqualsGradient(GradientValue other)
    {
      if (other.Angle != Angle || other.IsStripes != IsStripes || other._places.Length != _places.Length) return false;
      for (int i = 0; i < _places.Length; i++)
        if (_places[i] != other._places[i] || !_colours[i].EqualsColour(other._colours[i])) return false;
      return true;
    }

    public override bool Equals(object obj) => obj is GradientValue other && EqualsGradient(other);

    /// <summary>Leaves the colours out, which are equal when they're close.</summary>
    public override int GetHashCode() => (Angle.GetHashCode() * 397) ^ _places.Length;

    /// <summary>
    /// The call that makes it again, with each colour written by
    /// <paramref name="colour"/>. 3.3.9 writes stripes as a <c>(gradient:)</c>
    /// with places over 1, which is an error.
    /// </summary>
    internal string ToSource(Func<ColourValue, string> colour)
    {
      var source = new StringBuilder(IsStripes ? "(stripes:" : "(gradient:").Append(HarloweValue.FormatNumber(Angle));
      if (IsStripes) source.Append(',').Append(HarloweValue.FormatNumber(_places[1]));
      for (int i = 0; i < _places.Length; i += IsStripes ? 2 : 1)
      {
        if (!IsStripes) source.Append(',').Append(HarloweValue.FormatNumber(_places[i]));
        source.Append(',').Append(colour(_colours[i]));
      }
      return source.Append(')').ToString();
    }
  }
}

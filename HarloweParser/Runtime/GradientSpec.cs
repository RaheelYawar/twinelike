using System;
using System.Collections.Generic;
using System.Globalization;

namespace Harlowe.Runtime
{
  /// <summary>A colour at a place along a <see cref="GradientSpec"/>.</summary>
  public sealed class GradientStop
  {
    /// <summary>How far along it is: from 0 to 1, or in pixels when <see cref="GradientSpec.InPixels"/> is set.</summary>
    public readonly double Position;

    /// <summary>The colour there, as <see cref="StyleSpec.Color"/> is written.</summary>
    public readonly string Color;

    public GradientStop(double position, string color)
    {
      Position = position;
      Color = color ?? throw new ArgumentNullException(nameof(color));
    }
  }

  /// <summary>
  /// A background that fades from colour to colour along a line, from
  /// <c>(gradient:)</c> or <c>(stripes:)</c>, or from a CSS gradient in a string
  /// given to <c>(background:)</c>. Two stops at the same place make a hard edge.
  /// The line goes through the middle of the background and is as long as CSS's,
  /// <c>|width × sin(Angle)| + |height × cos(Angle)|</c>, so the first and last
  /// colours reach its corners.
  /// </summary>
  public sealed class GradientSpec : IEquatable<GradientSpec>
  {
    private static readonly GradientStop[] NoStops = new GradientStop[0];

    /// <summary>The whole gradient as a CSS <c>background-image</c>.</summary>
    public readonly string Css;

    /// <summary>Where the line points, in degrees clockwise from up, so 90 goes from left to right.</summary>
    public readonly double Angle;

    /// <summary>Whether the stops start again past the last one, as stripes do. Otherwise the first and last colours carry on.</summary>
    public readonly bool IsRepeating;

    /// <summary>Whether the stops' places are in pixels from the line's start, instead of shares of its length.</summary>
    public readonly bool InPixels;

    /// <summary>The colours in order, each no earlier than the one before it. Empty for a CSS string that only a browser can draw, such as a radial one.</summary>
    public readonly IReadOnlyList<GradientStop> Stops;

    private GradientSpec(string css, double angle, bool isRepeating, bool inPixels, IReadOnlyList<GradientStop> stops)
    {
      Css = css;
      Angle = angle;
      IsRepeating = isRepeating;
      InPixels = inPixels;
      Stops = stops;
    }

    internal GradientSpec(double angle, bool isRepeating, bool inPixels, IReadOnlyList<GradientStop> stops)
      : this(Write(angle, isRepeating, inPixels, stops), angle, isRepeating, inPixels, stops) { }

    public bool Equals(GradientSpec other) => other != null && other.Css == Css;
    public override bool Equals(object obj) => Equals(obj as GradientSpec);
    public override int GetHashCode() => Css.GetHashCode();
    public override string ToString() => Css;

    /// <summary>The same one with its places multiplied, and pointing another way unless <paramref name="angle"/> is null.</summary>
    internal GradientSpec Stretched(double by, double? angle)
    {
      var stops = new GradientStop[Stops.Count];
      for (int i = 0; i < stops.Length; i++) stops[i] = new GradientStop(Stops[i].Position * by, Stops[i].Color);
      return new GradientSpec(angle ?? Angle, IsRepeating, InPixels, stops);
    }

    private static string Write(double angle, bool isRepeating, bool inPixels, IReadOnlyList<GradientStop> stops)
    {
      var css = new System.Text.StringBuilder(isRepeating ? "repeating-linear-gradient(" : "linear-gradient(");
      css.Append(HarloweValue.FormatNumber(angle)).Append("deg, ");
      for (int i = 0; i < stops.Count; i++)
      {
        if (i > 0) css.Append(',');
        css.Append(stops[i].Color).Append(' ').Append(HarloweValue.FormatNumber(inPixels ? stops[i].Position : stops[i].Position * 100)).Append(inPixels ? "px" : "%");
      }
      return css.Append(')').ToString();
    }

    /// <summary>Whether <paramref name="css"/> starts as a gradient does.</summary>
    internal static bool IsGradient(string css)
    {
      int at = StartsWith(css, 0, "repeating-") ? "repeating-".Length : 0;
      return StartsWith(css, at, "linear-gradient(") || StartsWith(css, at, "radial-gradient(") || StartsWith(css, at, "conic-gradient(");
    }

    /// <summary>A CSS gradient, with its stops when it's a linear one whose places are all shares, all pixels, or left out.</summary>
    public static GradientSpec FromCss(string css)
    {
      if (css == null) throw new ArgumentNullException(nameof(css));
      bool isRepeating = StartsWith(css, 0, "repeating-");
      int open = css.IndexOf('(');
      if (StartsWith(css, isRepeating ? "repeating-".Length : 0, "linear-gradient(") && css.EndsWith(")", StringComparison.Ordinal))
      {
        var parts = Split(css.Substring(open + 1, css.Length - open - 2), ',');
        if (parts != null && parts.Count > 0)
        {
          double angle = 180;
          int first = TryReadAngle(parts[0], ref angle) ? 1 : 0;
          var stops = ReadStops(parts, first, out bool inPixels);
          if (stops != null) return new GradientSpec(css, angle, isRepeating, inPixels, stops);
        }
      }
      return new GradientSpec(css, 0, isRepeating, false, NoStops);
    }

    private static bool StartsWith(string text, int at, string start)
      => string.Compare(text, at, start, 0, start.Length, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>The pieces between <paramref name="separator"/>s that aren't in brackets, or null when the brackets don't match.</summary>
    private static List<string> Split(string text, char separator)
    {
      var parts = new List<string>();
      int depth = 0, start = 0;
      for (int i = 0; i <= text.Length; i++)
      {
        if (i == text.Length || depth == 0 && (separator == ' ' ? char.IsWhiteSpace(text[i]) : text[i] == separator))
        {
          string part = text.Substring(start, i - start).Trim();
          if (part.Length > 0 || separator != ' ') parts.Add(part);
          start = i + 1;
        }
        else if (text[i] == '(') depth++;
        else if (text[i] == ')' && --depth < 0) return null;
      }
      return depth == 0 ? parts : null;
    }

    private static bool TryReadAngle(string text, ref double angle)
    {
      if (TryReadNumber(text, "deg", 1, ref angle) || TryReadNumber(text, "grad", 0.9, ref angle)
        || TryReadNumber(text, "turn", 360, ref angle) || TryReadNumber(text, "rad", 180 / Math.PI, ref angle))
        return true;
      var words = Split(text.ToLowerInvariant(), ' ');
      if (words == null || words.Count < 2 || words.Count > 3 || words[0] != "to") return false;
      int x = 0, y = 0;
      for (int i = 1; i < words.Count; i++)
        switch (words[i])
        {
          case "right": x++; break;
          case "left": x--; break;
          case "top": y++; break;
          case "bottom": y--; break;
          default: return false;
        }
      if (x == 0 && y == 0 || words.Count == 3 && (x == 0 || y == 0)) return false;
      // The way to a corner depends on the shape of what's drawn. This is a square's.
      angle = (Math.Atan2(x, y) * 180 / Math.PI + 360) % 360;
      return true;
    }

    private static bool TryReadNumber(string text, string unit, double times, ref double number)
    {
      if (!text.EndsWith(unit, StringComparison.OrdinalIgnoreCase)
        || !double.TryParse(text.Substring(0, text.Length - unit.Length), NumberStyles.Float & ~NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out double read)
        || double.IsNaN(read) || double.IsInfinity(read * times)) return false;
      number = read * times;
      return true;
    }

    private static GradientStop[] ReadStops(List<string> parts, int first, out bool inPixels)
    {
      inPixels = false;
      bool inShares = false;
      var colors = new List<string>();
      var places = new List<double>();
      for (int i = first; i < parts.Count; i++)
      {
        var words = Split(parts[i], ' ');
        // A place with no colour moves the middle of a fade, which has no stop here.
        if (words == null || words.Count == 0 || words.Count > 3) return null;
        // Nor is an angle that's out of range, or in a unit CSS doesn't have, a colour.
        if (char.IsDigit(words[0][0]) || "+-.".IndexOf(words[0][0]) >= 0) return null;
        double place = 0;
        for (int j = 0; j < words.Count; j++)
        {
          bool isShare = TryReadNumber(words[j], "%", 0.01, ref place), isPixels = !isShare && TryReadNumber(words[j], "px", 1, ref place);
          if ((isShare || isPixels) != j > 0) return null;
          if (j == 0) continue;
          inShares |= isShare;
          inPixels |= isPixels;
          colors.Add(words[0]);
          places.Add(place);
        }
        if (words.Count == 1)
        {
          colors.Add(words[0]);
          places.Add(double.NaN);
        }
      }
      if (colors.Count < 2 || inShares && inPixels) return null;

      // CSS starts at 0, ends at 1, never goes back, and spaces the rest out evenly.
      if (double.IsNaN(places[0])) places[0] = 0;
      if (double.IsNaN(places[places.Count - 1]))
      {
        if (inPixels) return null;
        places[places.Count - 1] = 1;
      }
      double furthest = places[0];
      for (int i = 0; i < places.Count; i++)
        if (!double.IsNaN(places[i])) places[i] = furthest = Math.Max(furthest, places[i]);
      var stops = new GradientStop[places.Count];
      for (int i = 0, next = 0; i < stops.Length; i++)
      {
        if (double.IsNaN(places[i]))
        {
          while (next <= i || double.IsNaN(places[next])) next++;
          places[i] = places[i - 1] + (places[next] - places[i - 1]) / (next - i + 1);
        }
        stops[i] = new GradientStop(places[i], colors[i]);
      }
      return stops;
    }
  }
}

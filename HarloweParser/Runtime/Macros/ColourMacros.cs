using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(rgb: r, g, b, [a])</c> — a colour from red/green/blue components
  /// (0–255, fractional allowed) and an optional alpha (0–1). Registered under
  /// <c>rgb</c> and the alias <c>rgba</c>, matching reference's
  /// <c>[`rgb`,`rgba`]</c> registration in <c>ts/macrolib/values.ts</c> with its
  /// <c>[numberRange(0,255) ×3, optional(percent)]</c> signature.
  /// </summary>
  public class RgbMacro : IMacro
  {
    private readonly string _name;

    public RgbMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 3;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var r = ColourArgs.Component(_name, args[0], "red");
      if (r.IsError) return r;
      var g = ColourArgs.Component(_name, args[1], "green");
      if (g.IsError) return g;
      var b = ColourArgs.Component(_name, args[2], "blue");
      if (b.IsError) return b;
      var a = ColourArgs.Alpha(_name, args, 3);
      if (a.IsError) return a;

      return HarloweValue.OfColour(
        new ColourValue(r.AsNumber, g.AsNumber, b.AsNumber, a.AsNumber));
    }
  }

  /// <summary>
  /// <c>(hsl: h, s, l, [a])</c> — a colour from a hue angle in degrees plus
  /// saturation/lightness percentages (0–1) and an optional alpha (0–1).
  /// Registered under <c>hsl</c> and the alias <c>hsla</c>, matching
  /// reference's <c>[`hsl`,`hsla`]</c> registration with its
  /// <c>[Number, percent, percent, optional(percent)]</c> signature.
  ///
  /// <para>Hue takes <em>any</em> number and is silently rounded and wrapped
  /// into 0–359 (reference: "a value of 380 will become 20 … This allows you to
  /// cycle through hues easily by providing a steadily increasing variable"),
  /// so only saturation, lightness, and alpha are range-checked.</para>
  /// </summary>
  public class HslMacro : IMacro
  {
    private readonly string _name;

    public HslMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 3;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var h = ColourArgs.Hue(_name, args[0]);
      if (h.IsError) return h;
      var s = ColourArgs.Percent(_name, args[1], "saturation");
      if (s.IsError) return s;
      var l = ColourArgs.Percent(_name, args[2], "lightness");
      if (l.IsError) return l;
      var a = ColourArgs.Alpha(_name, args, 3);
      if (a.IsError) return a;

      // Reference rounds then wraps the hue into 0..359 rather than erroring.
      return HarloweValue.OfColour(
        ColourValue.FromHsl(ColourValue.WrapHue(h.AsNumber), s.AsNumber, l.AsNumber, a.AsNumber));
    }
  }

  /// <summary>
  /// <c>(lch: l, c, h, [a])</c> — a CIELAB LCH colour from lightness (0–1),
  /// chroma (0–132 in Harlowe 3.3.9), hue angle in degrees (rounded and wrapped
  /// into 0–359), and optional alpha (0–1). Registered under <c>lch</c> and the
  /// alias <c>lcha</c> (reference <c>values.ts</c>'s <c>[`lch`,`lcha`]</c>
  /// registration).
  /// </summary>
  public class LchMacro : IMacro
  {
    private readonly string _name;

    public LchMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 3;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var l = ColourArgs.Percent(_name, args[0], "lightness");
      if (l.IsError) return l;
      var c = ColourArgs.Chroma(_name, args[1]);
      if (c.IsError) return c;
      var h = ColourArgs.Hue(_name, args[2]);
      if (h.IsError) return h;
      var a = ColourArgs.Alpha(_name, args, 3);
      if (a.IsError) return a;

      return HarloweValue.OfColour(
        ColourValue.FromLch(l.AsNumber, c.AsNumber, ColourValue.WrapHue(h.AsNumber), a.AsNumber));
    }
  }

  /// <summary>
  /// <c>(complement: colour)</c> — rotates the given colour's CIELAB LCH hue by
  /// 180 degrees, matching Harlowe 3.3.9 (reference <c>values.ts</c>'s
  /// <c>"complement"</c> macro, which moved to OKLCH in 4.0).
  /// </summary>
  public class ComplementMacro : IMacro
  {
    public string Name => "complement";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var c = ColourArgs.Colour("complement", args[0]);
      if (c.IsError) return c;
      return HarloweValue.OfColour(c.AsColour.LchRotate(180.0));
    }
  }

  /// <summary>
  /// <c>(mix: p1, c1, p2, c2)</c> — mixes two colours in CIELAB LCH using two
  /// 0–1 ratios, matching Harlowe 3.3.9 (compare reference <c>values.ts</c>'s
  /// <c>"mix"</c> macro and <c>colour.ts</c>'s <c>mixLCH</c>, which added a
  /// leading colour-model string in 4.0).
  /// </summary>
  public class MixMacro : IMacro
  {
    public string Name => "mix";
    public int MinArgs => 4;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var p1 = ColourArgs.Percent("mix", args[0], "first ratio");
      if (p1.IsError) return p1;
      var c1 = ColourArgs.Colour("mix", args[1]);
      if (c1.IsError) return c1;
      var p2 = ColourArgs.Percent("mix", args[2], "second ratio");
      if (p2.IsError) return p2;
      var c2 = ColourArgs.Colour("mix", args[3]);
      if (c2.IsError) return c2;

      return HarloweValue.OfColour(ColourValue.MixLch(c1.AsColour, p1.AsNumber, c2.AsColour, p2.AsNumber));
    }
  }

  /// <summary>
  /// <c>(palette: type, colour)</c> — builds a four-colour array containing the
  /// input colour followed by three contrasting LCH colours for
  /// <c>"mono"</c>, <c>"adjacent"</c>, or <c>"triad"</c> (matched
  /// case/dash/underscore-insensitively). Follows Harlowe 3.3.9's LCH hue
  /// rotations (reference <c>values.ts</c>'s <c>"palette"</c> macro, which
  /// switched rotations to OKLCH in 4.0).
  /// </summary>
  public class PaletteMacro : IMacro
  {
    public string Name => "palette";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[0].Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"(palette:) type must be a String, got {args[0].Kind}");
      string type = MacroNames.Normalize(args[0].AsString);
      if (type != "mono" && type != "adjacent" && type != "triad")
        return HarloweValue.OfError(
          $"(palette:) type must be \"mono\", \"adjacent\", or \"triad\", got \"{args[0].AsString}\"");

      var bgVal = ColourArgs.Colour("palette", args[1]);
      if (bgVal.IsError) return bgVal;

      var (l, _, h) = bgVal.AsColour.ToLch();
      double curL = l <= 0.75 ? 0.75 + (l / 3.0) : 0.75 - ((1.0 - l) * 3.0);
      var text = ColourValue.FromLch(curL, 80.0, h, 1.0);
      curL += l <= 0.75 ? -0.1 : 0.1;
      if (curL < 0.5) curL = 0.5;
      var link = ColourValue.FromLch(curL, 80.0, h, 1.0);
      curL += l <= 0.85 ? 0.15 : -0.15;
      var hover = ColourValue.FromLch(curL, 80.0, h, 1.0);

      if (type == "adjacent")
      {
        text = text.LchRotate(-30.0);
        link = text.LchRotate(30.0);
        hover = text.LchRotate(60.0);
      }
      else if (type == "triad")
      {
        hover = text.LchRotate(180.0);
        link = text.LchRotate(140.0);
        text = text.LchRotate(-140.0);
      }

      return HarloweValue.OfArray(new List<HarloweValue>
      {
        bgVal,
        HarloweValue.OfColour(text),
        HarloweValue.OfColour(link),
        HarloweValue.OfColour(hover),
      });
    }
  }

  /// <summary>
  /// Shared argument validation for the colour-constructing macros. Each helper
  /// returns the validated <see cref="HarloweValue"/> or an in-prose error
  /// naming the component, so callers short-circuit on
  /// <see cref="HarloweValue.IsError"/>.
  /// </summary>
  internal static class ColourArgs
  {
    /// <summary>An RGB component: a number in 0–255 (fractional allowed, per reference's 3.2 relaxation).</summary>
    public static HarloweValue Component(string macro, HarloweValue v, string which)
    {
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Number)
        return HarloweValue.OfError($"({macro}:) {which} must be a number, got {v.Kind}");
      double n = v.AsNumber;
      if (double.IsNaN(n) || n < 0 || n > 255)
        return HarloweValue.OfError(
          $"({macro}:) {which} must be a number between 0 and 255, got {HarloweValue.FormatNumber(n)}");
      return v;
    }

    /// <summary>A 0–1 fraction (reference's <c>percent</c> type).</summary>
    public static HarloweValue Percent(string macro, HarloweValue v, string which)
    {
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Number)
        return HarloweValue.OfError($"({macro}:) {which} must be a number, got {v.Kind}");
      double n = v.AsNumber;
      if (double.IsNaN(n) || n < 0 || n > 1)
        return HarloweValue.OfError(
          $"({macro}:) {which} must be a number between 0 and 1, got {HarloweValue.FormatNumber(n)}");
      return v;
    }

    /// <summary>An LCH chroma component: a number in 0–132 (Harlowe 3.3.9's range).</summary>
    public static HarloweValue Chroma(string macro, HarloweValue v)
    {
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Number)
        return HarloweValue.OfError($"({macro}:) chroma must be a number, got {v.Kind}");
      double n = v.AsNumber;
      if (double.IsNaN(n) || n < 0 || n > 132)
        return HarloweValue.OfError(
          $"({macro}:) chroma must be a number between 0 and 132, got {HarloweValue.FormatNumber(n)}");
      return v;
    }

    /// <summary>A hue angle in degrees: any finite number (wrapped into 0–359 by the caller).</summary>
    public static HarloweValue Hue(string macro, HarloweValue v)
    {
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Number)
        return HarloweValue.OfError($"({macro}:) hue must be a number, got {v.Kind}");
      double h = v.AsNumber;
      if (double.IsNaN(h) || double.IsInfinity(h))
        return HarloweValue.OfError($"({macro}:) hue must be a finite number");
      return v;
    }

    /// <summary>A typed <see cref="HarloweValueKind.Colour"/> argument.</summary>
    public static HarloweValue Colour(string macro, HarloweValue v)
    {
      if (v.IsError) return v;
      if (v.Kind != HarloweValueKind.Colour)
        return HarloweValue.OfError($"({macro}:) requires a Colour, got {v.Kind}");
      return v;
    }

    /// <summary>
    /// The optional trailing alpha at <paramref name="index"/>: a 0–1 fraction,
    /// defaulting to fully opaque when absent.
    /// </summary>
    public static HarloweValue Alpha(string macro, List<HarloweValue> args, int index)
    {
      if (args.Count <= index) return HarloweValue.OfNumber(1);
      return Percent(macro, args[index], "alpha");
    }
  }
}

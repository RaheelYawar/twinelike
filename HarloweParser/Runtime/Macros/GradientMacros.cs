using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(gradient: Number, Percent, Colour, Percent, Colour, …) -> Gradient</c>:
  /// an angle in degrees, then colours and how far along each one is
  /// (<c>gradient</c> in <c>ts/macrolib/values.ts</c>). The stops can come in any
  /// order, and are sorted.
  /// </summary>
  public class GradientMacro : IMacro
  {
    public string Name => "gradient";
    public int MinArgs => 2;
    public int MaxArgs => int.MaxValue;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = Angle(Name, args, out double angle);
      if (error != null) return error;
      for (int i = 1; i < args.Count; i++)
      {
        bool fits = args[i].Kind == HarloweValueKind.Colour || args[i].Kind == HarloweValueKind.Number && args[i].AsNumber >= 0 && args[i].AsNumber <= 1;
        error = InputControls.CheckType(Name, args, i, fits, "a number between 0 and 1 or a colour");
        if (error != null) return error;
      }
      if (args.Count < 5) return HarloweValue.OfError("(gradient:) must be given at least 2 colour-stop pairs of numbers and colours.");
      for (int i = 1; i < args.Count; i++)
        if (args[i].Kind != (i % 2 == 1 ? HarloweValueKind.Number : HarloweValueKind.Colour))
          return HarloweValue.OfError("(gradient:) colour-stops should be pairs of numbers and colours, not colours and numbers.");
      if (args.Count % 2 == 0) return HarloweValue.OfError("This gradient has a colour-stop percent without a colour.");

      var places = new double[args.Count / 2];
      var order = new int[places.Length];
      for (int i = 0; i < places.Length; i++)
      {
        places[i] = args[2 * i + 1].AsNumber;
        order[i] = i;
      }
      // By place, and those at the same one as they were written.
      Array.Sort(order, (a, b) => places[a] != places[b] ? places[a].CompareTo(places[b]) : a.CompareTo(b));
      var sorted = new double[places.Length];
      var colours = new ColourValue[places.Length];
      for (int i = 0; i < order.Length; i++)
      {
        sorted[i] = places[order[i]];
        colours[i] = args[2 * order[i] + 2].AsColour;
      }
      return HarloweValue.OfGradient(new GradientValue(angle, false, sorted, colours));
    }

    /// <summary>The first value as whole degrees from 0 to 359.</summary>
    internal static HarloweValue Angle(string macro, List<HarloweValue> args, out double angle)
    {
      angle = 0;
      var error = InputControls.CheckType(macro, args, 0, args[0].Kind == HarloweValueKind.Number, "a number");
      if (error != null) return error;
      if (double.IsNaN(args[0].AsNumber) || double.IsInfinity(args[0].AsNumber))
        return HarloweValue.OfError($"({macro}:) needs an angle that isn't infinite.");
      angle = ColourValue.WrapHue(args[0].AsNumber);
      return null;
    }
  }

  /// <summary>
  /// <c>(stripes: Number, Number, Colour, Colour, …) -> Gradient</c>: an angle in
  /// degrees, the width of each stripe in pixels, and the stripes' colours, which
  /// repeat (<c>stripes</c> in <c>ts/macrolib/values.ts</c>).
  /// </summary>
  public class StripesMacro : IMacro
  {
    public string Name => "stripes";
    public int MinArgs => 4;
    public int MaxArgs => int.MaxValue;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = GradientMacro.Angle(Name, args, out double angle);
      if (error != null) return error;
      double width = args[1].Kind == HarloweValueKind.Number ? args[1].AsNumber : 0;
      error = InputControls.CheckType(Name, args, 1, width > 0 && !double.IsInfinity(width) && Math.Floor(width) == width, "a positive whole number");
      for (int i = 2; i < args.Count && error == null; i++)
        error = InputControls.CheckType(Name, args, i, args[i].Kind == HarloweValueKind.Colour, "a colour");
      if (error != null) return error;

      var places = new double[2 * (args.Count - 2)];
      var colours = new ColourValue[places.Length];
      for (int i = 0; i < places.Length; i++)
      {
        places[i] = (i + 1) / 2 * width;
        colours[i] = args[2 + i / 2].AsColour;
      }
      return HarloweValue.OfGradient(new GradientValue(angle, true, places, colours));
    }
  }
}

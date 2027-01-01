using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(border: "solid")</c>, or <c>(b4r:)</c>: a line around the hook, or one
  /// for each side, in CSS's order (<c>border</c> in
  /// <c>ts/macrolib/stylechangers.ts</c>). Names ignore case and hyphens.
  /// </summary>
  public class BorderMacro : IMacro
  {
    public BorderMacro(string name) { Name = name; }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var lines = new List<BorderLine>(args.Count);
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].IsError) return args[i];
        if (!TryReadLine(args[i], out var line))
          return HarloweValue.OfError($"{args[i].ObjectName} isn't a border for ({Name}:). It can be \"dotted\", \"dashed\", \"solid\", \"double\", \"groove\", \"ridge\", \"inset\", \"outset\" or \"none\".");
        lines.Add(line);
      }
      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { BorderLines = Sides<BorderLine>.From(lines) }));
    }

    private static bool TryReadLine(HarloweValue value, out BorderLine line)
    {
      line = BorderLine.None;
      if (value.Kind != HarloweValueKind.String) return false;
      switch (MacroNames.Normalize(value.AsString))
      {
        case "none": return true;
        case "dotted": line = BorderLine.Dotted; return true;
        case "dashed": line = BorderLine.Dashed; return true;
        case "solid": line = BorderLine.Solid; return true;
        case "double": line = BorderLine.Double; return true;
        case "groove": line = BorderLine.Groove; return true;
        case "ridge": line = BorderLine.Ridge; return true;
        case "inset": line = BorderLine.Inset; return true;
        case "outset": line = BorderLine.Outset; return true;
        default: return false;
      }
    }
  }

  /// <summary><c>(border-colour: red)</c> and its other spellings: one to four colours or CSS colour strings. Without a <c>(border:)</c> on the same hook it shows nothing.</summary>
  public class BorderColourMacro : IMacro
  {
    public BorderColourMacro(string name) { Name = name; }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 4;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var colours = new List<string>(args.Count);
      for (int i = 0; i < args.Count; i++)
      {
        var arg = args[i];
        if (arg.IsError) return arg;
        if (arg.Kind == HarloweValueKind.Colour)
        {
          colours.Add(arg.AsColour.ToCssString());
          continue;
        }
        if (arg.Kind != HarloweValueKind.String) return HarloweValue.OfError($"({Name}:) requires Colours or Strings, got {arg.Kind}");
        var invalid = StyleValueValidator.Validate(Name, arg.AsString);
        if (invalid != null) return invalid;
        colours.Add(arg.AsString);
      }
      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { BorderColors = Sides<string>.From(colours) }));
    }
  }

  /// <summary>
  /// The macros that take one to <see cref="MaxArgs"/> sizes in CSS pixels, each
  /// 0 or more, as 3.3.9 does: <c>(border-size:)</c>, <c>(corner-radius:)</c>
  /// and <c>(text-indent:)</c>. (4.0 gives them measurements with units.)
  /// </summary>
  public class PixelsMacro : IMacro
  {
    private readonly Func<List<double>, StyleSpec> _style;

    public PixelsMacro(string name, int maxArgs, Func<List<double>, StyleSpec> style)
    {
      Name = name;
      MaxArgs = maxArgs;
      _style = style;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs { get; }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var sizes = new List<double>(args.Count);
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].IsError) return args[i];
        if (args[i].Kind != HarloweValueKind.Number || !(args[i].AsNumber >= 0))
          return HarloweValue.OfError($"({Name}:) requires numbers of 0 or more, got {args[i].ObjectName}");
        sizes.Add(args[i].AsNumber);
      }
      return HarloweValue.OfChanger(Changer.FromStyle(_style(sizes)));
    }

    internal static StyleSpec BorderWidths(List<double> sizes) => new StyleSpec { BorderWidths = Sides<double>.From(sizes) };

    /// <summary>Text would run into round corners, so the radii are also the space inside each side.</summary>
    internal static StyleSpec Corners(List<double> radii)
    {
      var each = Sides<double>.From(radii);
      return new StyleSpec { CornerRadius = new CornerRadii(each.Top, each.Right, each.Bottom, each.Left), Padding = each };
    }

    internal static StyleSpec Indent(List<double> sizes) => new StyleSpec { TextIndent = sizes[0] };
  }

  /// <summary><c>(text-rotate: 45)</c> and its <c>-x</c>, <c>-y</c> and <c>-z</c>: the hook turned by an angle in degrees.</summary>
  public class TextRotateMacro : IMacro
  {
    private readonly RotationAxis _axis;

    public TextRotateMacro(string name, RotationAxis axis)
    {
      Name = name;
      _axis = axis;
    }

    public string Name { get; }
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[0].Kind != HarloweValueKind.Number) return HarloweValue.OfError($"({Name}:) requires a Number, got {args[0].Kind}");
      var style = new StyleSpec();
      style.Rotations.Add(new TextRotation(_axis, args[0].AsNumber));
      return HarloweValue.OfChanger(Changer.FromStyle(style));
    }
  }
}

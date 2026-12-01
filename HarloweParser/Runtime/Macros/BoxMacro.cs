using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(box: String, [Number])</c>, a changer that makes its hook a box: a
  /// block in the flow of the text whose width and left margin a sizing line
  /// such as <c>"=XX="</c> draws (see <see cref="SizingLine"/>), with an
  /// optional height in lines, carried to hosts as <see cref="StyleSpec.Box"/>.
  /// <c>(box: "=XX=", 3)</c> is a centred box half its container's width and
  /// 3 lines tall.
  ///
  /// <para>Follows the Harlowe 3.3.9 build's <c>macrolib/stylechangers</c>,
  /// whose type signature is <c>[String, optional(positiveInteger)]</c>.
  /// Arguments are checked in its order: the types first, so
  /// <c>(box: "XX", 0)</c> errors about the 0, then the sizing line. A height
  /// passes <c>positiveInteger</c> when it's at least 1 and its JavaScript
  /// string has no <c>.</c>, so <c>1e21</c> and Infinity pass and
  /// <c>1.5e21</c> (<c>"1.5e+21"</c>) doesn't. A browser clamps the
  /// <c>1.5e+21em</c> height 3.3.9 then writes and drops the
  /// <c>Infinityem</c> one, so a height past <see cref="int.MaxValue"/>
  /// becomes <see cref="int.MaxValue"/> here and Infinity means no height.</para>
  ///
  /// <para>Harlowe 4.0 takes a measurement such as <c>3Lh</c> for the height,
  /// and refuses a plain number (the <c>(box:)</c> loop in reference's
  /// <c>ts/macrolib/stylechangers.ts</c>, typed <c>optional(Measure)</c>).
  /// Measurements aren't implemented here, so a story declaring Harlowe 4
  /// gets the 3.3.9 reading too, as <c>(text-size:)</c> does.</para>
  /// </summary>
  public class BoxMacro : IMacro
  {
    public string Name => "box";
    public int MinArgs => 1;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var line = args[0];
      if (line.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (box:) macro's 1st value should be a string, not {line.ObjectName}.");

      int? heightLines = null;
      if (args.Count > 1)
      {
        var height = args[1];
        if (!IsPositiveInteger(height))
          return HarloweValue.OfError($"The (box:) macro's 2nd value should be a positive whole number of lines, not {height.ObjectName}.");
        double lines = height.AsNumber;
        if (!double.IsPositiveInfinity(lines))
          heightLines = lines >= int.MaxValue ? int.MaxValue : (int)lines;
      }

      if (!SizingLine.TryParse(line.AsString, out double marginLeft, out double size))
        return HarloweValue.OfError($"The (box:) macro requires {SizingLine.Requirement}, not \"{line.AsString}\".");

      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Box = new BoxSpec(size, marginLeft, heightLines) }));
    }

    /// <summary>Reference's <c>positiveInteger</c> type: a number, not NaN, at least 1, whose JavaScript string has no <c>.</c>.</summary>
    private static bool IsPositiveInteger(HarloweValue value)
    {
      if (value.Kind != HarloweValueKind.Number) return false;
      double n = value.AsNumber;
      return !double.IsNaN(n) && n >= 1 && HarloweValue.FormatNumber(n).IndexOf('.') < 0;
    }
  }
}

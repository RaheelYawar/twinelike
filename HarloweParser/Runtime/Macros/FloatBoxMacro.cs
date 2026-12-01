using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(float-box: String, String)</c>, a changer that makes its hook a panel
  /// fixed to the window, carried to hosts as <see cref="StyleSpec.FloatBox"/>.
  /// The first sizing line (see <see cref="SizingLine"/>) gives its left edge
  /// and width as shares of the window's width, the second its top edge and
  /// height as shares of the window's height:
  /// <c>(float-box: "X====", "Y====")</c> is a panel in the top-left corner, a
  /// fifth of the window each way.
  ///
  /// <para>Follows the Harlowe 3.3.9 build's <c>macrolib/stylechangers</c>,
  /// where it shares <c>(box:)</c>'s code: the type signature
  /// <c>[String, String]</c> is checked first, so <c>(float-box: "XX", 3)</c>
  /// errors about the 3, then both sizing lines, the error naming the first
  /// bad one.</para>
  /// </summary>
  public class FloatBoxMacro : IMacro
  {
    public string Name => "float-box";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (float-box:) macro's 1st value should be a string, not {args[0].ObjectName}.");
      if (args[1].Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (float-box:) macro's 2nd value should be a string, not {args[1].ObjectName}.");

      string across = args[0].AsString;
      string down = args[1].AsString;
      if (!SizingLine.TryParse(across, out double left, out double width))
        return NotASizingLine(across);
      if (!SizingLine.TryParse(down, out double top, out double height))
        return NotASizingLine(down);

      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { FloatBox = new FloatBoxSpec(left, top, width, height) }));
    }

    private static HarloweValue NotASizingLine(string line)
      => HarloweValue.OfError($"The (float-box:) macro requires {SizingLine.Requirement}, not \"{line}\".");
  }
}

using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(button: [String])</c>, a changer that draws the links in its hook as
  /// buttons, carried to hosts as <see cref="StyleSpec.Button"/>:
  /// <c>(button:)[[Go to the cemetery]]</c> is a full-width button, and
  /// <c>(button: "=XXX=")</c> one three-fifths wide and centred, by a sizing
  /// line (see <see cref="SizingLine"/>).
  ///
  /// <para>Follows the Harlowe 3.3.9 build's <c>macrolib/stylechangers</c>:
  /// a string must be a sizing line, so an empty one is refused too, and without one
  /// the button is full width with no margin, which
  /// <see cref="ButtonSpec.MarginLeftPercent"/> keeps as <c>null</c>. There the
  /// button's class is an attribute that <c>(text-style: "none")</c> leaves in
  /// place, so <c>(button: "=XXX=")+(text-style: "none")</c> is still a
  /// full-width button. Here it's part of the style layer, which
  /// <c>(text-style: "none")</c> clears.</para>
  /// </summary>
  public class ButtonMacro : IMacro
  {
    public string Name => "button";
    public int MinArgs => 0;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args.Count == 0)
        return Button(new ButtonSpec(100, null));

      var line = args[0];
      if (line.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (button:) macro's 1st value should be a string, not {line.ObjectName}.");
      if (!SizingLine.TryParse(line.AsString, out double marginLeft, out double width))
        return HarloweValue.OfError($"The string given to (button:) should be {SizingLine.Requirement}, not \"{line.AsString}\".");
      return Button(new ButtonSpec(width, marginLeft));
    }

    private static HarloweValue Button(ButtonSpec button)
      => HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Button = button }));
  }
}

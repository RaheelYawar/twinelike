using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(text-size: 1.5)[hook]</c>. Returns a <see cref="Changer"/> that sets
  /// <see cref="StyleSpec.FontSize"/> to the number in <c>rem</c>, so
  /// <c>(text-size: 1.5)</c> gives <c>"1.5rem"</c>: that many times the
  /// story's base text size, whatever size the text around it has. Harlowe
  /// 3.3.9 sets <c>24 × n</c> pixels, its base size, so a size inside another,
  /// a heading or a superscript doesn't compound as <c>em</c> would (measured).
  /// The number can't be negative, as 3.3.9's <c>nonNegativeNumber</c>.
  /// Registered under <c>text-size</c> and the alias <c>size</c>.
  /// </summary>
  public class TextSizeMacro : IMacro
  {
    private readonly string _name;

    public TextSizeMacro(string name) { _name = name; }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var arg = args[0];
      if (arg.IsError) return arg;
      if (arg.Kind != HarloweValueKind.Number || !(arg.AsNumber >= 0))
        return HarloweValue.OfError($"The ({_name}:) macro's 1st value is {arg.ObjectName}, but should be a number between 0 and Infinity.");
      var size = HarloweValue.FormatNumber(arg.AsNumber) + "rem";
      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { FontSize = size }));
    }
  }
}

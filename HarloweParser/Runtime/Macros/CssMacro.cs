using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(css: "color: red")[hook]</c>. Returns a <see cref="Changer"/> that
  /// puts the string on <see cref="StyleSpec.Css"/> as it is, with a semicolon
  /// at its end if it had none, so that another can follow it (<c>css</c> in
  /// <c>ts/macrolib/stylechangers.ts</c>).
  /// </summary>
  public class CssMacro : IMacro
  {
    public string Name => "css";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var arg = args[0];
      if (arg.IsError) return arg;
      if (arg.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"(css:) requires a String, got {arg.Kind}");
      string css = arg.AsString;
      if (!css.TrimEnd().EndsWith(";", StringComparison.Ordinal)) css += ";";
      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Css = css }));
    }
  }
}

using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(hover-style: (text-colour: red))[hook]</c>: styles that only show while
  /// the pointer is over the hook. They arrive as <see cref="StyleSpec.Hover"/>,
  /// for the host to show (<c>hover-style</c> in
  /// <c>ts/macrolib/stylechangers.ts</c>).
  /// </summary>
  public class HoverStyleMacro : IMacro
  {
    public string Name => "hover-style";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[0].Kind != HarloweValueKind.Changer) return HarloweValue.OfError($"(hover-style:) requires a Changer, got {args[0].Kind}");
      var style = args[0].AsChanger.StyleAlone();
      if (style == null) return HarloweValue.OfError("The changer given to (hover-style:) must only change the hook's style.");
      return HarloweValue.OfChanger(Changer.FromStyle(new StyleSpec { Hover = style }));
    }
  }
}

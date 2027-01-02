using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(action: "mouseover")</c>: what the player does to a link to use it,
  /// one of <c>"click"</c>, <c>"doubleclick"</c>, <c>"mouseover"</c> and
  /// <c>"mouseout"</c> (<c>action</c> in <c>ts/macrolib/stylechangers.ts</c>).
  /// Given to a <c>(link:)</c> or a <c>(click:)</c>, it takes the place of the
  /// click. Attached to a passage link, a <c>(cycling-link:)</c> or another
  /// command that shows a link, it's as good as a click, which goes on working,
  /// as measured on 3.3.9, and it arrives as <see cref="StyleSpec.LinkAction"/>.
  /// Anywhere else it does nothing.
  ///
  /// <para>In 3.3.9 <c>(action: "click")</c> on a passage link leaves it
  /// working on a double click alone, which looks like a mistake, since its
  /// article calls that an unchanged link. Here it's unchanged.</para>
  /// </summary>
  public class ActionMacro : IMacro
  {
    public string Name => "action";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[0].Kind == HarloweValueKind.String)
      {
        switch (ChangerCall.InsensitiveName(args[0].AsString))
        {
          case "click": return Of(InteractionKind.Click);
          case "doubleclick": return Of(InteractionKind.DoubleClick);
          case "mouseover": return Of(InteractionKind.MouseOver);
          case "mouseout": return Of(InteractionKind.MouseOut);
        }
      }
      return HarloweValue.OfError("(action:) requires \"click\", \"doubleclick\", \"mouseover\" or \"mouseout\".");
    }

    private static HarloweValue Of(InteractionKind kind) => HarloweValue.OfChanger(Changer.FromAction(kind));
  }
}

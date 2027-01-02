using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(scroll: ?page, 0.5)</c> and <c>(scroll: ?page, ?hook)</c>: ask the host
  /// to scroll, which it finds in <see cref="RenderResult.Scrolls"/>. It looks
  /// for the hooks when the page is done, as reference waits for the next
  /// animation frame (<c>scroll</c> in <c>ts/macrolib/commands.ts</c>).
  /// </summary>
  public class ScrollMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "scroll";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].IsError) return args[0];
      if (args[1].IsError) return args[1];
      if (args[0].Kind != HarloweValueKind.HookName)
        return HarloweValue.OfError($"The (scroll:) macro's 1st value is {args[0].ObjectName}, but should be a hook name (like ?this).");
      if (args[1].Kind != HarloweValueKind.HookName && !(args[1].Kind == HarloweValueKind.Number && args[1].AsNumber >= 0 && args[1].AsNumber <= 1))
        return HarloweValue.OfError($"The (scroll:) macro's 2nd value is {args[1].ObjectName}, but should be a number between 0 and 1 or a hook name (like ?this).");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      if (context.RequestScroll == null || !HookArgs.SpendOnWalk(HookArgs.Roots(context, context.Output), context, context.Output)) return null;
      bool byName = args[1].Kind == HarloweValueKind.HookName;
      context.RequestScroll(new ScrollCall(args[0].AsHookName, byName ? 0 : args[1].AsNumber, byName ? args[1].AsHookName : null));
      return null;
    }
  }
}

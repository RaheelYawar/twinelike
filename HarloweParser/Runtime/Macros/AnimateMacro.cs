using System;
using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(animate: hooks, "name", [time])</c>: plays a transition on hooks that
  /// are showing. It's a <c>(change:)</c> with a transition that plays once more
  /// each time, in a layer with a new <see cref="StyleSpec.TransitionId"/>, and
  /// takes the time, delay and skip of a transition changer attached to it
  /// (<c>animate</c> in <c>ts/macrolib/stylechangers.ts</c>).
  /// </summary>
  public class AnimateMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "animate";
    public int MinArgs => 2;
    public int MaxArgs => 3;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      if (args[0].Kind != HarloweValueKind.HookName) return HarloweValue.OfError($"(animate:) requires a hook name as its first argument, got {args[0].Kind}");
      string name = NameOf(args[1]);
      if (name == null || name == "instant" || Array.IndexOf(TransitionMacro.Names, name) < 0)
        return HarloweValue.OfError("(animate:) requires the name of a transition other than \"instant\" as its second argument: "
          + string.Join(", ", TransitionMacro.Names, 1, TransitionMacro.Names.Length - 1) + ".");
      if (args.Count > 2 && !(args[2].Kind == HarloweValueKind.Number && args[2].AsNumber > 0))
        return HarloweValue.OfError("(animate:) requires a positive number as its third argument.");
      return null;
    }

    private static string NameOf(HarloweValue value) => value.Kind == HarloweValueKind.String ? MacroNames.Normalize(value.AsString) : null;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      var root = MacroContext.ResolveLiveRoot(context, context.Output);
      if (root == null) return null;

      var attached = context.AttachedTransition;
      var animation = new Enchantment
      {
        Target = args[0].AsHookName,
        Changer = Changer.FromTransition(new StyleSpec
        {
          Transition = NameOf(args[1]),
          TransitionTime = attached?.TransitionTime ?? (args.Count > 2 ? args[2].AsNumber : (double?)null),
          TransitionDelay = attached?.TransitionDelay,
          TransitionSkip = attached?.TransitionSkip,
        }),
        Animates = true,
        Skipped = new HashSet<Rendering.RenderNode>(),
      };
      ChangeMacro.Apply(root, animation, context);
      if (animation.Skipped.Count == 0) return null;

      // An empty or hidden hook has it too, should it be filled by the time the render ends.
      var waiting = animation.Skipped;
      animation.Skipped = null;
      context.AtRenderEnd(() => EnchantmentPass.Apply(root, animation, context, null, waiting.Contains));
      return null;
    }
  }
}

using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(change: target, changer-or-lambda)</c>. A one-shot enchantment
  /// command: resolves the target — a hook name, or a string matched against
  /// rendered prose — in the render tree built so far and applies the changer
  /// (or the changer a <c>via</c> lambda produces per match) to every match,
  /// right now. It doesn't persist, but it does reach the hooks and text written
  /// after it in the same piece of source, or in one around it, which
  /// <see cref="LaterChanges"/> sees to. Produces no visible output of its own.
  /// </summary>
  public class ChangeMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "change";
    public int MinArgs => 2;
    public int MaxArgs => 2;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => EnchantmentMacroSupport.Validate(args, "(change:)", out _);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = EnchantmentMacroSupport.Validate(args, "(change:)", out var enchantment);
      if (error != null) return error;

      // Resolve against the session's live tree rather than the current
      // renderer's output, so a (change:) inside a custom macro's body
      // (whose output is a sealed builder) still targets the live tree.
      // Without a live tree (a plain buffer unit test) — no-op. A null source
      // leaves the wraps untagged, so the enchant pass's disenchant sweep
      // never unwinds them — one-shot semantics.
      var liveRoot = MacroContext.ResolveLiveRoot(context, context.Output);
      if (liveRoot != null) Apply(liveRoot, enchantment, context);
      return null;
    }

    internal static void Apply(Rendering.RenderRoot liveRoot, Enchantment enchantment, MacroContext context)
    {
      var inner = EnchantmentMacroSupport.InnerOf(enchantment, context);
      for (int i = 0; i < inner.Count; i++) EnchantmentPass.Apply(liveRoot, inner[i], context, source: null);
      EnchantmentPass.Apply(liveRoot, enchantment, context, source: null);
      if (context.LaterChanges == null) context.LaterChanges = new LaterChanges(liveRoot);
      context.LaterChanges.Add(enchantment);
    }
  }
}

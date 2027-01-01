using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(hook: String) -> Changer</c>: names the hook it's attached to, in place
  /// of any name it was written with, so <c>(hook: "a")|b&gt;[x]</c> answers to
  /// <c>?a</c> and not <c>?b</c>, as in 3.3.9. The name is stored through
  /// reference's <c>insensitiveName</c>, lower case without dashes or
  /// underscores. A command takes no name, since reference names the
  /// <c>&lt;tw-expression&gt;</c>, which <c>?a</c> doesn't match.
  /// </summary>
  public class HookMacro : IMacro
  {
    public string Name => "hook";
    public int MinArgs => 1;
    public int MaxArgs => 1;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var value = args[0];
      if (value.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"The (hook:) macro's 1st value is {value.ObjectName}, but should be a string.");
      string name = value.AsString;
      if (name.Length == 0) return HarloweValue.OfError("The string given to (hook:) was empty.");
      string insensitive = InsensitiveName(name);
      if (insensitive.Length == 0)
        return HarloweValue.OfError($"The string given to (hook:), \"{name}\", contained only dashes and underscores.");
      return HarloweValue.OfChanger(Changer.FromPatches(new HookNamePatch { Name = insensitive }));
    }

    /// <summary>Reference's <c>insensitiveName</c> in <c>ts/utils.ts</c>: lower case, without underscores or hyphens.</summary>
    private static string InsensitiveName(string name)
    {
      var lower = name.ToLowerInvariant();
      var sb = new System.Text.StringBuilder(lower.Length);
      for (int i = 0; i < lower.Length; i++)
        if (lower[i] != '_' && lower[i] != '-') sb.Append(lower[i]);
      return sb.ToString();
    }
  }

  /// <summary>
  /// <c>(link-show: String, ...HookName) -> Command</c>: a link that, clicked,
  /// turns back into plain text and reveals the hidden hooks named, as
  /// <c>(show:)</c> does, following reference's <c>clickEvent</c> in
  /// <c>ts/macrolib/links.ts</c>: <c>link.contents().unwrap()</c>, then each hook.
  /// <c>?page</c> is accepted and does nothing, as in 3.3.9.
  ///
  /// <para>A changer attached to it styles the link and each hook it reveals, as
  /// reference uses it twice, with <c>transitionDeferred</c> on the link: a
  /// transition plays on the revealed hooks rather than the link.</para>
  /// </summary>
  public class LinkShowMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "link-show";
    public int MinArgs => 2;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Validate(args, out _);

    private static HarloweValue Validate(List<HarloweValue> args, out string text)
    {
      var error = LinkMacroSupport.ValidateText(args[0], "(link-show:)", out text);
      if (error != null) return error;
      for (int i = 1; i < args.Count; i++)
        if (args[i].Kind != HarloweValueKind.HookName)
          return HarloweValue.OfError($"The (link-show:) macro's {i + 1}{MacroRegistry.OrdinalSuffix(i + 1)} value is {args[i].ObjectName}, but should be a hook name (like ?this).");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => Plant(args, context, null);

    /// <summary>
    /// Plants the link into <see cref="MacroContext.Output"/>, with an anchor
    /// after it where an error from the reveal shows, and arms its click.
    /// <paramref name="attached"/> is the changer written before it, which the
    /// revealed hooks take.
    /// </summary>
    internal static HarloweValue Plant(List<HarloweValue> args, MacroContext context, Changer attached)
    {
      var error = Validate(args, out var text);
      if (error != null) return error;
      if (context.Output == null)
        return HarloweValue.OfError("(link-show:) can only be used in passage prose in this engine");
      // Outside a tree-building render there's nothing to arm: show the
      // label, as a planted one shows.
      if (!(context.Output is RenderTreeBuilder builder))
      {
        BodyRenderer.PrintLabel(text, context.Output, context);
        return null;
      }

      string regionId = context.AllocateRegionId();
      BodyRenderer.PlantLink(builder, regionId, text, false, context);
      builder.PlantAnchor(regionId);
      var hooks = args.GetRange(1, args.Count - 1);
      context.Interactions.Add(new Interaction
      {
        Order = context.NextWrapOrder(),
        LabelTarget = true,
        Kind = InteractionKind.Click,
        RegionId = regionId,
        RenderDeferredHook = output =>
        {
          // The label is prose again before any hook is revealed, so a revealed
          // (replace: ?link) doesn't find it.
          if (context.LiveRoot != null)
          {
            var labels = new List<RenderNode>();
            RenderNodes.CollectWhere(context.LiveRoot, n => n is RenderHookNode h && h.LabelRegionId == regionId, labels);
            for (int i = 0; i < labels.Count; i++) ((RenderHookNode)labels[i]).LabelRegionId = null;
          }
          ShowMacro.Reveal(hooks, context, output, attached);
        },
      });
      return null;
    }
  }

  /// <summary>
  /// <c>(rerun: ...HookName) -> Command</c>: renders each visible hook named
  /// again from its source as written, replacing what's there, in the temp
  /// variables where it was written as they are now. It shares
  /// <c>(show:)</c>'s registration in reference's <c>ts/macrolib/commands.ts</c>,
  /// where <c>(data !== undefined) === (name === `rerun`)</c> leaves hidden hooks
  /// alone. Measured on 3.3.9: a <c>(replace:)</c> is undone, links inside show
  /// once, an <c>(after:)</c> hook isn't rerun, and a hook rerun from inside
  /// itself is rendered once.
  ///
  /// <para><c>?page</c> errors as for <c>(show:)</c>. <c>?passage</c> is an
  /// in-prose error when the command runs: 3.3.9 throws there, and 4.0
  /// re-renders the whole passage, which this engine doesn't.</para>
  /// </summary>
  public class RerunMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "rerun";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => HookArgs.Check("rerun", args);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      Rerun(args, context, context.Output, null);
      return null;
    }

    internal static void Rerun(List<HarloweValue> args, MacroContext context, IRenderOutput output, Changer attached)
    {
      // A false condition attached stops it, as measured.
      if (attached != null && !attached.IsEnabled) return;
      var styles = attached?.GetStyleLayers();
      // A (verbatim:) or (collapse:) attached applies to what reruns, as for (show:).
      bool verbatim = attached != null && attached.IsVerbatim;
      bool collapse = attached != null && attached.Collapses && !context.CollapseEachRender;
      var roots = HookArgs.Roots(context, output);
      if (roots.Count == 0) return;

      for (int a = 0; a < args.Count; a++)
      {
        if (context.RenderBlocked) return;
        if (!HookArgs.SpendOnWalk(roots, context, output)) return;
        var targets = HookResolver.Resolve(roots, args[a].AsHookName, context);
        // A line has no code of its own to run again.
        HookWraps.TakeOff(roots, targets);
        for (int t = 0; t < targets.Count; t++)
        {
          // A (goto:) or a custom macro's output in an earlier rerun ends it.
          if (context.RenderBlocked) return;
          if (targets[t] is RenderRoot page)
          {
            // Only the page itself, not a custom macro body's own root.
            if (context.LiveRoot == null || ReferenceEquals(page, context.LiveRoot))
              output?.Error("(rerun:) can't rerun ?passage here.");
            continue;
          }
          if (!(targets[t] is RenderHookNode hook) || hook.Original == null) continue;
          // Only a visible hook reruns: not one hidden, nor one a (hide:) is
          // waiting to hide once it's built.
          if (hook.Hidden != null || ((IHideable)hook).PendingHide) continue;
          if (!ShowMacro.RenderInto(hook, hook.Original, roots, styles, verbatim, collapse, keepAnchors: false, context, output)) return;
        }
      }
    }
  }
}

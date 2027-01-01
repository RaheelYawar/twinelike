using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(hidden:)</c>. A changer that hides the hook it's attached to, like
  /// <c>(if: false)</c>. Reference's entry in <c>ts/macrolib/stylechangers.ts</c>.
  /// </summary>
  public class HiddenMacro : IMacro
  {
    public string Name => "hidden";
    public int MinArgs => 0;
    public int MaxArgs => 0;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
      => HarloweValue.OfChanger(Changer.FromPatches(new HiddenPatch()));
  }

  /// <summary>
  /// <c>(show: ?name, …)</c>. Shows every named hook that's hidden, by
  /// <c>|name)[…]</c>, <c>(hidden:)</c>, a false condition or <c>(hide:)</c>,
  /// and leaves other hooks alone. Reference's entry in <c>ts/macrolib/commands.ts</c>.
  ///
  /// <para>A hook hidden before it rendered runs when it's shown, with the temp
  /// variables it could see where it was written. One <c>(hide:)</c> hid gets
  /// its content back as it was, without running again. Either way, anything
  /// revision macros put there while it was hidden goes. It can only find hooks
  /// already on the page. A changer attached to the command styles what it
  /// renders, and a false condition stops it, so the hook stays hidden. Neither
  /// touches content coming back from <c>(hide:)</c>, as in reference.
  /// Reference also lets a revision, <c>(for:)</c> or link changer steer the
  /// reveal, which isn't implemented: they have no effect here.</para>
  /// </summary>
  public class ShowMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "show";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => HookArgs.Check("show", args);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;
      Reveal(args, context, context.Output, null);
      return null;
    }

    /// <summary>
    /// Reveals the hidden hooks that <paramref name="args"/> name, in the live
    /// page and in whatever <paramref name="output"/> is still building, which
    /// is where a hook written in the same click's content is.
    /// </summary>
    internal static void Reveal(List<HarloweValue> args, MacroContext context, IRenderOutput output, Changer attached)
    {
      var how = new HookRendering(attached, true, context);
      var roots = HookArgs.Roots(context, output);
      if (roots.Count == 0) return;

      for (int a = 0; a < args.Count; a++)
      {
        if (context.RenderBlocked) return;
        // Only (link-show:) lets ?page through, and it does nothing.
        if (args[a].AsHookName.IsPage) continue;
        if (!HookArgs.SpendOnWalk(roots, context, output)) return;
        var targets = ToReveal(roots, args[a].AsHookName, context);
        for (int t = 0; t < targets.Count; t++)
        {
          // A (goto:) or a custom macro's output in an earlier reveal ends it.
          if (context.RenderBlocked) return;
          if (!(targets[t] is IHideable node)) continue;
          // A (hide:) of a node still being built hasn't happened yet. Reference
          // would have hidden it and this would put it back, so neither happens.
          if (node.PendingHide) { node.PendingHide = false; continue; }
          var content = node.HiddenContent;
          if (content == null) continue;
          if (content.Detached != null)
          {
            // Reference's elem.empty().append(data).
            node.HiddenContent = null;
            node.Children.Clear();
            node.Children.AddRange(content.Detached);
            continue;
          }
          // Reference applies the changer only where it renders, so a false
          // condition stops a hook rendering but not (hide:)'s content coming back.
          if (how.Enabled && node is RenderHookNode hook && !RenderInto(hook, hook.Hidden, roots, how, context, output)) return;
        }
      }
    }

    /// <summary>What <paramref name="name"/> selects, found apart from <see cref="Reveal"/>, whose nested calls need a small stack frame.</summary>
    private static List<RenderNode> ToReveal(List<RenderNode> roots, HookNameValue name, MacroContext context)
    {
      var targets = new List<RenderNode>(HookResolver.Resolve(roots, name, context));
      // A line has never been hidden, so its wrap has nothing to show.
      HookWraps.TakeOff(roots, targets);
      targets.RemoveAll(node => node is RenderRoot && !(ReferenceEquals(node, context.LiveRoot) && SelectsPassage(roots, name, context)));
      return targets;
    }

    /// <summary>Whether <paramref name="name"/> selects <c>?passage</c>, and not just <c>?page</c>, which here is the same node but in reference is <c>&lt;tw-story&gt;</c>, never hidden.</summary>
    private static bool SelectsPassage(List<RenderNode> roots, HookNameValue name, MacroContext context)
    {
      if (!name.HasPage)
      {
        var found = new List<RenderNode>(HookResolver.Resolve(roots, name, context));
        bool has = found.Contains(context.LiveRoot);
        HookWraps.TakeOff(roots, found);
        return has;
      }
      if (name.Sum == null || name.HasSteps) return false;
      for (int i = 0; i < name.Sum.Count; i++)
        if (SelectsPassage(roots, name.Sum[i], context)) return true;
      return false;
    }

    /// <summary>True when <paramref name="nodes"/> hold nothing but empty wrappers: anonymous, untagged hooks and style layers with nothing in them.</summary>
    private static bool OnlyEmptyWrappers(List<RenderNode> nodes)
    {
      for (int i = 0; i < nodes.Count; i++)
      {
        switch (nodes[i])
        {
          case RenderHookNode wrapper when wrapper.Name == null && wrapper.Hidden == null
              && wrapper.RevealRegionId == null && wrapper.LabelRegionId == null && wrapper.SourceRegionId == null:
            if (!OnlyEmptyWrappers(wrapper.Children)) return false;
            break;
          case RenderStyleNode style:
            if (!OnlyEmptyWrappers(style.Children)) return false;
            break;
          default:
            return false;
        }
      }
      return true;
    }

    /// <summary>
    /// Renders <paramref name="content"/> into <paramref name="hook"/>, in place of
    /// what's there: a hidden hook <c>(show:)</c> reveals, or a visible one
    /// <c>(rerun:)</c> renders again. False when the nested-render or
    /// page-search limits refused it.
    /// </summary>
    internal static bool RenderInto(RenderHookNode hook, HiddenHookContent content, List<RenderNode> roots, HookRendering how, MacroContext context, IRenderOutput output)
    {
      // Finding where the hook sits searches the page, once per hook revealed,
      // so it's charged like any other search. Uncharged, a (show:) of thousands
      // of hooks on a page that printed itself ran for minutes.
      if (!HookArgs.SpendOnWalk(roots, context, output)) return false;
      var refusal = context.EnterCustomMacro(content.CostOf != null ? content.CostOf() : content.Cost);
      if (refusal != NestedRenderRefusal.None)
      {
        output?.Error(refusal == NestedRenderRefusal.TooDeep
          ? "Printing this expression may have trapped me in an infinite loop."
          : "Printing stopped: " + MacroContext.OverBudgetMessage);
        return false;
      }
      try
      {
        // Cleared first, so a (show:) of this hook inside its own content does nothing.
        hook.Hidden = null;
        how.AddInner(hook, context);
        bool insideCollapse = RenderNodes.IsInsideCollapse(roots, hook, out var owner);
        // A hook a builder is still writing, rerun from inside itself, is set
        // aside first, so what follows the (rerun:) in the first pass isn't
        // added after the new contents.
        // The rerun's own builder then owns the hook, so a revision or rerun in
        // what it renders moves that builder aside, not the one set aside here.
        if (((IHideable)hook).Writer != null)
        {
          ((IHideable)hook).Writer.MoveAside(hook);
          ((IHideable)hook).Writer = null;
        }
        // What a revision put here goes. A (click:) anchor stays armed for a reveal.
        if (how.KeepsAnchors) hook.Children.RemoveAll(node => !(node is RenderHookNode inner && inner.RevealRegionId != null));
        else hook.Children.Clear();

        // The hook is this builder's base, built until FinishBase.
        var builder = new RenderTreeBuilder(hook, owner);
        bool opened = builder.PushStyles(how.Styles);
        // Reference renders a reveal or rerun straight into the hook, so its
        // styles and the hook its content renders in are layers, with no element
        // of their own. Then a revision or rerun of this hook from inside still
        // finds the rest of this pass cut off, as in 3.3.9: |a)[(replace: ?a)[A]
        // (append: ?a)[Z]x](show: ?a) is A, not AZ.
        if (opened) builder.ExtendLayers();
        builder.NextHookIsLayer = true;
        if ((how.Verbatim || how.Collapse) && content.RenderView != null) content.RenderView(builder, insideCollapse, how.Verbatim, how.Collapse);
        else content.Render(builder, insideCollapse);
        // Unspent when the content opened no hook, as a link's label doesn't.
        builder.NextHookIsLayer = false;
        if (opened) builder.PopStyle();
        builder.FinishBase();
        // A render that wrote nothing leaves its wrapper hook, inside any style
        // the changer added, which would make the hook look filled to an
        // enchantment or a (click:).
        if (OnlyEmptyWrappers(hook.Children)) hook.Children.Clear();
      }
      finally
      {
        context.ExitCustomMacro();
      }
      return true;
    }
  }

  /// <summary>How <c>(show:)</c> or <c>(rerun:)</c> renders each hook it reaches: what the changer attached to it asks for.</summary>
  internal sealed class HookRendering
  {
    private readonly List<Enchantment> _inner;

    /// <summary>False when a condition in the changer was.</summary>
    public readonly bool Enabled;

    public readonly List<StyleSpec> Styles;

    /// <summary>Shows the hook as written, for a <c>(verbatim:)</c>.</summary>
    public readonly bool Verbatim;

    /// <summary>For a <c>(collapse:)</c>, though only while the passage renders, when reference's <c>collapse()</c> at the passage's end still reaches it.</summary>
    public readonly bool Collapse;

    /// <summary>Whether a <c>(click:)</c> anchor stays armed on the hook, as it does in a reveal. A rerun replaces everything, as reference's <c>append: 'replace'</c> does.</summary>
    public readonly bool KeepsAnchors;

    public HookRendering(Changer attached, bool keepsAnchors, MacroContext context)
    {
      KeepsAnchors = keepsAnchors;
      Enabled = attached == null || attached.IsEnabled;
      if (attached == null) return;
      Styles = attached.GetStyleLayers();
      _inner = attached.InnerEnchantments;
      Verbatim = attached.IsVerbatim;
      Collapse = attached.Collapses && !context.CollapseEachRender;
    }

    public void AddInner(RenderHookNode hook, MacroContext context)
    {
      if (_inner != null && _inner.Count > 0) EnchantmentPass.AddInner(_inner, hook, context.NextWrapOrders(_inner.Count), context);
    }
  }

  /// <summary>
  /// <c>(hide: ?name, …)</c>. Hides every named hook that's showing, keeping its
  /// content as it is for <c>(show:)</c> to put back. Reference's entry in
  /// <c>ts/macrolib/commands.ts</c>: a command that can't have changers
  /// attached, refuses <c>?page</c>, and leaves a hook that's already hidden
  /// alone. While hidden, the hook's content is out of the page, so nothing
  /// can find, change or click it, but revision macros can still fill the
  /// empty hook, and <c>(show:)</c> throws that away.
  ///
  /// <para>A hook that's hidden while it's still rendering, from inside it or
  /// from a revision, custom macro or reveal running meanwhile, hides all of
  /// its content when it's finished, because reference renders the content
  /// before running its macros. <c>?passage</c> hides the whole passage the
  /// same way, and <c>?link</c> leaves each link empty.</para>
  /// </summary>
  public class HideMacro : IMacro, ICommandCheck, ITakesHookNames
  {
    public string Name => "hide";
    public int MinArgs => 1;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
      => HookArgs.Check("hide", args);

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = ((ICommandCheck)this).Check(args, context);
      if (error != null) return error;

      var output = context.Output;
      var roots = HookArgs.Roots(context, output);
      for (int a = 0; a < args.Count && roots.Count > 0; a++)
      {
        if (!HookArgs.SpendOnWalk(roots, context, output)) return null;
        var targets = HookResolver.Resolve(roots, args[a].AsHookName, context);
        for (int t = 0; t < targets.Count; t++)
        {
          if (!(targets[t] is IHideable node)) continue;
          // ?passage is the page, not the content a click is still building.
          if (node is RenderRoot && !ReferenceEquals(node, context.LiveRoot)) continue;
          if (node.Writer != null) node.PendingHide = node.HiddenContent == null;
          else RenderNodes.Hide(node);
        }
      }
      return null;
    }
  }

  /// <summary>What <c>(show:)</c>, <c>(hide:)</c> and <c>(rerun:)</c> share.</summary>
  internal static class HookArgs
  {
    /// <summary>Reference's signature check, <c>[rest(HookSet)]</c>, and its shared refusal of <c>?page</c>.</summary>
    public static HarloweValue Check(string macro, List<HarloweValue> args)
    {
      for (int i = 0; i < args.Count; i++)
      {
        if (args[i].Kind != HarloweValueKind.HookName)
          return HarloweValue.OfError($"The ({macro}:) macro's {i + 1}{MacroRegistry.OrdinalSuffix(i + 1)} value is {args[i].ObjectName}, but should be a hook name (like ?this).");
        if (args[i].AsHookName.HasPage)
          return HarloweValue.OfError("You can't (hide:) the ?page. Sorry.");
      }
      return null;
    }

    /// <summary>The live page, then whatever <paramref name="output"/> is still building.</summary>
    public static List<RenderNode> Roots(MacroContext context, IRenderOutput output)
    {
      var roots = new List<RenderNode>(2);
      if (context.LiveRoot != null) roots.Add(context.LiveRoot);
      var own = (output as RenderTreeBuilder)?.Root;
      if (own != null && !ReferenceEquals(own, context.LiveRoot)) roots.Add(own);
      return roots;
    }

    /// <summary>Charges one search of every root. False, with the error shown, when the budget refuses it.</summary>
    public static bool SpendOnWalk(List<RenderNode> roots, MacroContext context, IRenderOutput output)
    {
      for (int r = 0; r < roots.Count; r++)
      {
        if (context.TrySpendOnTargetWalk(roots[r], also: r > 0)) continue;
        output?.Error(MacroContext.OverBudgetMessage);
        return false;
      }
      return true;
    }
  }
}

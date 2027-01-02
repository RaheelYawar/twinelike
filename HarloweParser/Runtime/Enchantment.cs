using System;
using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A registered, persistent restyling: a <c>(enchant:)</c> macro's target
  /// query plus the changer to apply to every match. Unlike <c>(change:)</c>
  /// — which applies once, at the point it runs — an enchantment is held on
  /// <see cref="MacroContext.Enchantments"/> and re-applied by
  /// <see cref="EnchantmentPass"/> after the passage finishes rendering, so it
  /// catches hooks declared after the macro and content rewritten by revision
  /// macros. The analogue of the reference Harlowe runtime's
  /// <c>section.enchantments</c> list + <c>updateEnchantments()</c>.
  ///
  /// <para>
  /// Exactly one of <see cref="Target"/> / <see cref="StringTarget"/> is set,
  /// and exactly one of <see cref="Changer"/> / <see cref="Lambda"/> —
  /// mirroring reference's <c>Enchantment</c> descriptor, which carries either
  /// a <c>changer</c> or a <c>lambda</c> property over a scope built from
  /// either a HookSet or a string (<c>HookSet.from(Scope)</c> in
  /// <c>ts/macrolib/enchantments.ts</c>).
  /// </para>
  /// </summary>
  public class Enchantment
  {
    /// <summary>The hook-name query re-resolved against the live render tree on each pass. Null when <see cref="StringTarget"/> is set.</summary>
    public HookNameValue Target;

    /// <summary>Literal prose to match (<c>(enchant: "gold", …)</c>). Each occurrence is wrapped as an addressable hook per pass. Null when <see cref="Target"/> is set.</summary>
    public string StringTarget;

    /// <summary>The changer applied to every node the target resolves to. Null when <see cref="Lambda"/> is set.</summary>
    public Changer Changer;

    /// <summary>
    /// A <c>via</c> lambda evaluated per match to produce that match's changer
    /// (<c>(enchant: ?a, via (opacity: pos * 0.25))</c>), with <c>pos</c> bound
    /// to the 1-based match position. Null when <see cref="Changer"/> is set.
    /// </summary>
    public LambdaValue Lambda;

    /// <summary>When its macro ran, among the page's enchantments and interactions: a later one's wraps go inside an earlier one's.</summary>
    internal long Order;

    /// <summary>How many matches it has styled, for a <c>(change:)</c>, which styles what's written after it later on.</summary>
    internal int Changed;

    /// <summary>Set by <c>(animate:)</c>: its transition plays on every match, however long that has been showing, and takes the place of the last one there.</summary>
    internal bool Animates;

    /// <summary>When not null, gets the matches that were passed over as they had nothing in them.</summary>
    internal HashSet<RenderNode> Skipped;

    /// <summary>The node an <c>(enchant-in:)</c> is attached to, or its kin. It styles what's strictly inside this, and this itself where a match holds it. Null for one that reaches the whole page.</summary>
    internal RenderNode In;

    /// <summary>The same as a query, for an <c>(enchant-in:)</c> given to <c>(enchant:)</c> or <c>(change:)</c>: that macro's own target. Null, as is <see cref="InStringTarget"/>, for any other.</summary>
    internal HookNameValue InTarget;
    internal string InStringTarget;

    /// <summary>A copy of its target and changer, to run at <paramref name="order"/>.</summary>
    internal Enchantment Copy(long order)
      => new Enchantment { Target = Target, StringTarget = StringTarget, Changer = Changer, Lambda = Lambda, Order = order };

    /// <summary>True when <paramref name="other"/> has the same target and the same changer, or a lambda written at the same place.</summary>
    internal bool DoesTheSameAs(Enchantment other)
      => Equals(Target, other.Target) && StringTarget == other.StringTarget && Equals(Changer, other.Changer)
         && ReferenceEquals(Lambda?.Node, other.Lambda?.Node);

    /// <summary>The transition ids this enchantment has given, by the hook or passage they were given in. See <see cref="EnchantmentPass"/>.</summary>
    internal Dictionary<RenderNode, GivenTransitionIds> TransitionIds;
  }

  /// <summary>The ids an enchantment gave its matches in one hook or the passage, in page order, and the render the hook was in when it gave them.</summary>
  internal sealed class GivenTransitionIds
  {
    public long Render;
    public readonly List<long> Ids = new List<long>();
  }

  /// <summary>
  /// Runs the registered enchantments over a finished render tree — the
  /// analogue of Harlowe's <c>updateEnchantments()</c>. Invoked after a
  /// passage's main render and again after every dispatch re-render, so an
  /// enchantment catches hooks declared after the macro, revision-rewritten
  /// content, and content spliced in by a click event.
  ///
  /// <para>
  /// Idempotent by construction: <see cref="Update"/> first <em>disenchants</em>
  /// — unwraps every <see cref="RenderStyleNode"/> and string-occurrence
  /// <see cref="RenderHookNode"/> tagged with a non-null
  /// <c>SourceEnchantment</c> — and then re-applies each enchantment fresh. So
  /// running the pass N times on the same tree gives the same result as running
  /// it once, no matter how the tree mutated between passes. <c>(change:)</c>'s
  /// wraps carry no source tag and are left intact (one-shot semantics —
  /// survive across passes).
  /// </para>
  /// </summary>
  public static class EnchantmentPass
  {
    /// <summary>
    /// Apply every enchantment in <paramref name="enchantments"/> to
    /// <paramref name="root"/>. Each enchantment's target is resolved fresh —
    /// it is a query, not a cached node list — and its changer wraps every
    /// match, placed among the match's other wraps by
    /// <see cref="TargetWraps"/>. A disenchant sweep runs first so prior
    /// applications don't double up. <paramref name="ctx"/> supplies the store
    /// and invoker for <c>via</c>-lambda evaluation; when null, lambda
    /// enchantments are skipped (changer enchantments still apply). Null-safe;
    /// tolerates malformed entries.
    /// </summary>
    public static void Update(RenderRoot root, IReadOnlyList<Enchantment> enchantments, MacroContext ctx = null)
    {
      if (root == null) return;
      if (enchantments != null) Reapply(root, WithInner(root, enchantments, ctx), ctx);
      // What's made after this pass belongs to the next render.
      root.TransitionIds?.EndRender();
    }

    /// <summary>
    /// As <see cref="Update"/>, for a dialog's message while the page waits.
    /// Only a <c>(char-style:)</c> or <c>(line-style:)</c> reaches it, or an
    /// <c>(enchant-in:)</c> for the same: reference looks for every other target
    /// in the passage alone.
    /// </summary>
    internal static void UpdateDialog(RenderRoot root, MacroContext ctx)
    {
      if (!ctx.HasInnerEnchantments) return;
      var all = new List<Enchantment>(WithInner(root, new Enchantment[0], ctx));
      for (int i = all.Count - 1; i >= 0; i--)
      {
        var target = all[i].Target?.InPage();
        if (target == null) all.RemoveAt(i);
        else if (!ReferenceEquals(target, all[i].Target))
        {
          var whole = all[i];
          all[i] = whole.Copy(whole.Order);
          all[i].Target = target;
          all[i].In = whole.In;
          // Shared, so the ones it gives this time are its own next time.
          if (whole.TransitionIds == null) whole.TransitionIds = new Dictionary<RenderNode, GivenTransitionIds>();
          all[i].TransitionIds = whole.TransitionIds;
        }
      }
      Reapply(root, all, ctx);
    }

    private static void Reapply(RenderRoot root, IReadOnlyList<Enchantment> all, MacroContext ctx)
    {
      Disenchant(root);
      TargetWraps.GatherPage(root);

      var parents = new NodeParents(root);
      var before = new MatchesBefore(root, all, ctx);
      for (int i = 0; i < all.Count; i++)
        if (all[i] != null) Apply(root, all[i], ctx, all[i], parents, before);
    }

    /// <summary>
    /// Gives a hook the <c>(enchant-in:)</c> family's enchantments in the changer
    /// it just rendered with. It keeps them however its contents change, and the
    /// next <see cref="Update"/> applies them. When it has them already, the new
    /// ones take their place, where 3.3.9 adds one more each time a
    /// <c>(live:)</c> hook or a <c>(link-repeat:)</c> runs, so that sizes
    /// multiply and the page slows down. <paramref name="order"/> is the first one's, taken before the hook's
    /// contents rendered, as reference adds them then, so that they go outside
    /// those of a hook inside.
    /// </summary>
    internal static void AddInner(List<Enchantment> inner, RenderNode hook, long order, MacroContext ctx)
    {
      if (inner == null || inner.Count == 0 || hook == null || ctx == null) return;
      ctx.HasInnerEnchantments = true;
      var all = hook.InnerEnchantments ?? (hook.InnerEnchantments = new List<Enchantment>());
      // The last ones it got stay as they are, with the transitions they've played.
      int last = all.Count - inner.Count, same = 0;
      while (last >= 0 && same < inner.Count && all[last + same].DoesTheSameAs(inner[same])) same++;
      if (same == inner.Count)
      {
        for (int i = 0; i < inner.Count; i++) all[last + i].Order = order + i;
        return;
      }
      for (int i = 0; i < inner.Count; i++)
      {
        int old = all.Count - i - 1;
        while (old >= 0 && !all[old].DoesTheSameAs(inner[i])) old--;
        if (old >= 0) all.RemoveAt(old);
        var copy = inner[i].Copy(order + i);
        copy.In = hook;
        all.Add(copy);
      }
    }

    /// <summary>The page's enchantments and the ones its hooks have, in the order their macros ran.</summary>
    private static IReadOnlyList<Enchantment> WithInner(RenderRoot root, IReadOnlyList<Enchantment> enchantments, MacroContext ctx)
    {
      if (ctx == null || !ctx.HasInnerEnchantments) return enchantments;
      var nodes = new List<RenderNode>();
      RenderNodes.CollectWhere(root, node => node.InnerEnchantments != null, nodes);
      if (root.InnerEnchantments != null) nodes.Add(root);
      var inner = new List<Enchantment>();
      for (int i = 0; i < nodes.Count; i++) inner.AddRange(nodes[i].InnerEnchantments);
      inner.Sort((a, b) => a.Order.CompareTo(b.Order));

      var all = new List<Enchantment>(enchantments.Count + inner.Count);
      int next = 0;
      for (int i = 0; i < enchantments.Count; i++)
      {
        while (next < inner.Count && enchantments[i] != null && inner[next].Order < enchantments[i].Order) all.Add(inner[next++]);
        all.Add(enchantments[i]);
      }
      for (; next < inner.Count; next++) all.Add(inner[next]);
      return all;
    }

    /// <summary>
    /// Apply one enchantment to <paramref name="root"/> — the shared core of
    /// the persistent pass and one-shot <c>(change:)</c> (which passes a null
    /// <paramref name="source"/> so its wraps carry no disenchant tag and
    /// survive later passes). Resolves the target (hook query, or string
    /// occurrences wrapped fresh), skips completely empty hooks (reference's
    /// <c>:empty</c> check — they're invisible and don't count toward
    /// <c>pos</c>) but never the page, whose element is never empty, and
    /// applies either the fixed changer or the per-match changer the
    /// <c>via</c> lambda produces. A <c>(change:)</c>'s wraps go outside every
    /// enchantment's, as <see cref="TargetWraps"/> describes.
    /// </summary>
    public static void Apply(RenderRoot root, Enchantment enchantment, MacroContext ctx, Enchantment source)
      => Apply(root, enchantment, ctx, source, null);

    /// <summary>As above, for a <c>(change:)</c>, but only the matches <paramref name="reaches"/> picks, unless that's null, and <c>pos</c> carries on from the last time.</summary>
    internal static void Apply(RenderRoot root, Enchantment enchantment, MacroContext ctx, Enchantment source, Func<RenderNode, bool> reaches)
      => Apply(root, enchantment, ctx, source, null, null, reaches);

    private static void Apply(RenderRoot root, Enchantment enchantment, MacroContext ctx, Enchantment source, NodeParents parents, MatchesBefore before, Func<RenderNode, bool> reaches = null)
    {
      if (root == null || enchantment == null) return;
      if (enchantment.Changer == null && enchantment.Lambda == null) return;
      if (source == null && enchantment.Order == 0) enchantment.Order = ctx?.NextWrapOrder() ?? 0;
      long order = source != null ? enchantment.Order : TargetWraps.ChangeOrder(enchantment.Order);

      // Tag persistent wraps so the next pass's disenchant unwinds them back
      // to plain prose before re-matching; (change:)'s (source null) stay,
      // exactly like its style layers.
      Action<RenderHookNode> tagWrap = wrap => wrap.SourceEnchantment = source;
      IReadOnlyList<RenderNode> hooks = null, targets;
      // For a target inside a hook, which of the page's matches it came from: several when that match holds several of the hooks.
      List<int> matchOf = null;
      if (enchantment.In != null) hooks = new[] { enchantment.In };
      else if (enchantment.InTarget != null || enchantment.InStringTarget != null)
      {
        hooks = ResolveTargets(root, enchantment.InTarget, enchantment.InStringTarget, tagWrap, ctx);
        if (hooks == null) return;
      }
      if (parents == null) parents = new NodeParents(root);
      if (enchantment.In != null && enchantment.Target != null && enchantment.Target.IsPerPlace)
      {
        // What it styles doesn't depend on the rest of the page, so that isn't
        // searched each time. Only a lambda's `it` does, by its place there.
        targets = ResolveIn(enchantment.In, enchantment.Target, tagWrap, ctx, parents);
        if (targets == null) ctx.ShowTargetWalkRefusal(root);
        else if (enchantment.Lambda != null)
        {
          int first = before.Count(enchantment.In, enchantment.Target);
          matchOf = new List<int>(targets.Count);
          for (int i = 0; i < targets.Count; i++) matchOf.Add(first + i);
        }
      }
      else
        targets = hooks == null
          ? ResolveTargets(root, enchantment.Target, enchantment.StringTarget, tagWrap, ctx)
          : ResolveTargets(root, enchantment.Target, enchantment.StringTarget, tagWrap, ctx, new HooksAround(hooks, parents), out matchOf);
      if (targets == null)
      {
        if (source == null && hooks != null) HookWraps.TakeOff(root, hooks);
        return;
      }

      int pos = source == null ? enchantment.Changed : 0, matched = -1;
      bool lambdaFailed = false;
      Changer changer = null;
      Dictionary<RenderNode, int> matchesIn = null;
      for (int i = 0; i < targets.Count; i++)
      {
        var target = targets[i];
        int match = matchOf == null ? i : matchOf[i];
        // Reference skips completely empty hooks — `|A>[]` is hidden by CSS
        // there and must not be enchanted nor advance pos (the `:empty` filter,
        // which also covers a link whose label a revision emptied). The page's
        // element always holds the passage's, so it's never empty, and nor is
        // a hook with the (change:) itself in it.
        if (reaches != null && !reaches(target)) continue;
        bool page = ReferenceEquals(target, root);
        bool holdsThis = source == null && (target as IHideable)?.Writer != null;
        if (!page && !holdsThis && target is IRenderContainer c && !IsMatchedText(target) && RenderNodes.IsEmpty(c))
        {
          enchantment.Skipped?.Add(target);
          continue;
        }

        if (match != matched)
        {
          matched = match;
          pos++;
          // First lambda failure replaced its match with the error and killed
          // the lambda for the remaining matches (reference nulls it out).
          if (enchantment.Lambda == null) changer = enchantment.Changer;
          else
            changer = lambdaFailed || ctx == null ? null
              : EvaluateViaLambda(root, enchantment.Lambda, enchantment.Target, enchantment.StringTarget,
                                  match + 1, pos, ctx, target, out lambdaFailed);
        }
        if (changer == null) continue;
        // Only the changer's styles restyle what's already rendered: a
        // revision or a (for:) makes content, so it's ignored here.
        var styles = changer.GetStyleLayers(passageLink: TargetWraps.InPassageLink(parents, target));
        if (styles.Count == 0) continue;
        var wrap = Changer.StyleNodeFor(styles, source);
        if (page) MarkWholePage(wrap);
        if (enchantment.Animates && root.TransitionIds != null)
        {
          TargetWraps.TakeOffAnimation(root, parents, target, root.TransitionIds.CurrentRender);
          wrap.AnimatedIn = root.TransitionIds.CurrentRender;
          wrap.Styles[0].TransitionId = root.TransitionIds.Next();
        }
        else GiveTransitionId(root, enchantment, target, wrap, parents, ref matchesIn);
        TargetWraps.Place(root, parents, target, wrap, wrap, order);
      }
      // A (change:) is over now, and its styles stay without the wraps.
      if (source != null) return;
      enchantment.Changed = pos;
      HookWraps.TakeOff(root, targets);
      if (hooks != null) HookWraps.TakeOff(root, hooks);
    }

    // 3.3.9 plays an enchantment's transition each time it applies, expedited
    // by the time since its target, or the nearest element around it, was
    // last rendered into. So it plays in full on what the same render made or
    // filled, and is already over on what was shown before. Here such a match
    // gets an id, kept on later passes until its hook is rendered into again,
    // and any other match gets none. A match is known by the hook or passage
    // it's dated by and its place among the enchantment's matches there, as a
    // text match is wrapped afresh each pass.
    private static void GiveTransitionId(RenderRoot root, Enchantment enchantment, RenderNode target, RenderStyleNode wrap,
      NodeParents parents, ref Dictionary<RenderNode, int> matchesIn)
    {
      var source = root.TransitionIds;
      if (source == null) return;
      bool named = false;
      for (int i = 0; i < wrap.Styles.Count && !named; i++) named = wrap.Styles[i]?.Transition != null;
      if (!named) return;

      // Read before the wrap goes around the target.
      RenderNode dated = target;
      long render = TransitionIdSource.RenderedIn(dated);
      while (render == 0 && dated != null)
      {
        dated = parents.TryGetParent(dated, out var parent) ? parent as RenderNode : null;
        render = TransitionIdSource.RenderedIn(dated);
      }
      if (render == 0) return;

      if (matchesIn == null) matchesIn = new Dictionary<RenderNode, int>();
      matchesIn.TryGetValue(dated, out int place);
      matchesIn[dated] = place + 1;

      if (enchantment.TransitionIds == null) enchantment.TransitionIds = new Dictionary<RenderNode, GivenTransitionIds>();
      enchantment.TransitionIds.TryGetValue(dated, out var given);
      long id = 0;
      if (given != null && given.Render == render && place < given.Ids.Count) id = given.Ids[place];
      else if (render == source.CurrentRender)
      {
        if (given == null || given.Render != render)
        {
          given = new GivenTransitionIds { Render = render };
          enchantment.TransitionIds[dated] = given;
        }
        while (given.Ids.Count <= place) given.Ids.Add(source.Next());
        id = given.Ids[place];
      }
      if (id == 0) return;
      for (int i = 0; i < wrap.Styles.Count; i++)
        if (wrap.Styles[i]?.Transition != null) wrap.Styles[i].TransitionId = id;
    }

    /// <summary>Marks the layers of a wrap around the page <see cref="StyleSpec.WholePage"/>.</summary>
    internal static void MarkWholePage(RenderStyleNode wrap)
    {
      for (int i = 0; i < wrap.Styles.Count; i++)
        if (wrap.Styles[i] != null) wrap.Styles[i].WholePage = true;
    }

    /// <summary>
    /// Evaluate a per-match <c>via</c> lambda that must produce an enchantable
    /// changer — the shared core of the enchantment pass's lambda form and the
    /// interaction macros' second-argument lambda (reference runs both through
    /// the same <c>enchantScope</c> loop). <c>it</c> is the target's
    /// <paramref name="match"/>th match, or the string, and <paramref name="pos"/>,
    /// which leaves out empty hooks, is <c>pos</c>; sandboxed by
    /// <see cref="MacroContext.PushSideEffectGuard"/> so pass-time evaluation
    /// can't clobber queued navigation, the registration lists, or the RNG. A
    /// non-changer result, an error, or a changer that can't enchant replaces
    /// <paramref name="target"/> with an in-prose error and sets
    /// <paramref name="failed"/> (reference replaces the element and ignores
    /// the rest of the scope).
    /// </summary>
    internal static Changer EvaluateViaLambda(RenderRoot root, LambdaValue lambda,
                                              HookNameValue hookTarget, string stringTarget,
                                              int match, int pos, MacroContext ctx, RenderNode target, out bool failed)
    {
      failed = false;

      // Reference's `it` is the one match, `?a's 1st` (`scope.getProperty(i)`).
      var item = hookTarget != null
        ? HarloweValue.OfHookName(hookTarget.Narrowed(HookStep.At(match)))
        : HarloweValue.OfString(stringTarget);

      HarloweValue result;
      using (ctx.PushSideEffectGuard())
        result = LambdaInvoker.EvalTransform(lambda, item, pos, ctx);

      string message;
      if (result.IsError)
        message = result.ErrorMessage;
      else if (result.Kind != HarloweValueKind.Changer)
        message = $"The 'via' lambda must return a changer, not {result.ObjectName}";
      else if (!result.AsChanger.CanEnchant)
        message = "The changer produced by the 'via' lambda can't include a revision, enchantment, or interaction changer like (replace:), (click:), or (link:)";
      else
        return result.AsChanger;

      failed = true;
      ReplaceWithError(root, target, message);
      if (ctx != null) ctx.LinesMoved++;
      return null;
    }

    /// <summary>
    /// Resolve a hook-name-or-string target against the tree — the shared
    /// front of the enchant and interaction passes (and their per-pass
    /// re-resolution contract: a hook name is a fresh query, and a string
    /// target's occurrences, or a hook name's characters and lines, are wrapped
    /// fresh). Each new wrap is handed to <paramref name="tagWrap"/> so the
    /// caller stamps its own strip/disenchant tag. Returns <c>null</c> when the
    /// entry has no target at all, or when <paramref name="ctx"/>'s walk budget
    /// is used up, in which case the page shows the budget error.
    /// </summary>
    internal static IReadOnlyList<RenderNode> ResolveTargets(RenderRoot root, HookNameValue hookTarget,
                                                             string stringTarget, Action<RenderHookNode> tagWrap,
                                                             MacroContext ctx)
      => ResolveTargets(root, hookTarget, stringTarget, tagWrap, ctx, null, out _);

    /// <summary>
    /// As above, but only what's inside <paramref name="hooks"/>, unless null.
    /// <paramref name="matchOf"/> has the place among all the page's matches of
    /// the one each result came from, or is null when they're the same.
    /// </summary>
    private static IReadOnlyList<RenderNode> ResolveTargets(RenderRoot root, HookNameValue hookTarget,
                                                            string stringTarget, Action<RenderHookNode> tagWrap,
                                                            MacroContext ctx, HooksAround hooks, out List<int> matchOf)
    {
      matchOf = null;
      if (hookTarget == null && stringTarget == null) return null;
      if (ctx != null && !ctx.TrySpendOnTargetWalk(root))
      {
        ctx.ShowTargetWalkRefusal(root);
        return null;
      }

      if (hookTarget != null)
        return hooks == null ? HookResolver.Resolve(root, hookTarget, ctx, tagWrap) : HookResolver.ResolveInside(root, hookTarget, ctx, tagWrap, hooks, out matchOf);

      var wraps = TextOccurrenceFinder.FindAndWrap(root, stringTarget, null, hooks);
      var list = new List<RenderNode>(wraps.Count);
      for (int i = 0; i < wraps.Count; i++)
      {
        tagWrap?.Invoke(wraps[i]);
        list.Add(wraps[i]);
        // One that ran across nodes has gathered them in the first one's place.
        if (ctx != null && wraps[i].Children.Count > 1) ctx.LinesMoved++;
      }
      return list;
    }

    /// <summary>How many of the page's characters or links come before each hook with enchantments of its own, counted once a pass, and again only once enchanting has moved or taken out some.</summary>
    private sealed class MatchesBefore
    {
      private readonly RenderRoot _root;
      private readonly IReadOnlyList<Enchantment> _all;
      private readonly MacroContext _context;
      private Dictionary<RenderNode, int> _characters, _links;
      private int _moved;

      public MatchesBefore(RenderRoot root, IReadOnlyList<Enchantment> all, MacroContext context)
      {
        _root = root;
        _all = all;
        _context = context;
      }

      public int Count(RenderNode hook, HookNameValue target)
      {
        if (_characters == null || (_context != null && _moved != _context.LinesMoved))
        {
          _moved = _context?.LinesMoved ?? 0;
          _characters = new Dictionary<RenderNode, int>();
          _links = new Dictionary<RenderNode, int>();
          var hooks = new HashSet<RenderNode>();
          for (int i = 0; i < _all.Count; i++)
            if (_all[i]?.In != null) hooks.Add(_all[i].In);
          HookResolver.CountBefore(_root, hooks, _characters, _links);
        }
        (target.IsCharacters ? _characters : _links).TryGetValue(hook, out int count);
        return count;
      }
    }

    /// <summary>The characters or links in one node, or null when the walk budget is used up. None when an earlier lambda's error has taken the node off the page.</summary>
    private static IReadOnlyList<RenderNode> ResolveIn(RenderNode hook, HookNameValue target, Action<RenderHookNode> tagWrap, MacroContext ctx, NodeParents parents)
    {
      int depth = 0;
      var top = hook;
      for (; !(top is RenderRoot) && parents.TryGetParent(top, out var parent) && parent is RenderNode up; top = up) depth++;
      if (!(top is RenderRoot)) return new RenderNode[0];
      if (ctx != null && !ctx.TrySpendOnTargetWalk(hook, above: depth)) return null;
      var found = new List<RenderNode>(HookResolver.Resolve(hook, target, ctx, tagWrap));
      // A link isn't in itself.
      found.Remove(hook);
      if (hook is IRenderContainer container) parents.RecordIn(container);
      return found;
    }

    /// <summary>True for a wrap around matched text, which is never empty: a line with only an empty hook on it still counts, as in reference.</summary>
    internal static bool IsMatchedText(RenderNode node) => node is RenderHookNode hook && hook.IsMatch;

    /// <summary>
    /// Swap a failed lambda's match for an in-prose error — reference's
    /// <c>e.replaceWith(error.render())</c>. When the match is the root itself
    /// (<c>?page</c>), it can't be replaced in a parent, so its content becomes
    /// the error instead.
    /// </summary>
    private static void ReplaceWithError(RenderRoot root, RenderNode target, string message)
    {
      var error = new RenderErrorNode { Message = message };
      if (RenderNodes.ReplaceChild(root, target, error)) return;
      if (target is IRenderContainer container)
      {
        container.Children.Clear();
        container.Children.Add(error);
      }
    }

    /// <summary>
    /// Walk <paramref name="container"/> and unwrap every
    /// <see cref="RenderStyleNode"/> or <see cref="RenderHookNode"/> whose
    /// <c>SourceEnchantment</c> is non-null — i.e. every style layer and
    /// string-occurrence wrap produced by a previous <see cref="Update"/>.
    /// Layers from <c>(text-style:)</c> / <c>(change:)</c> have a null source
    /// tag and stay intact.
    /// </summary>
    public static void Disenchant(IRenderContainer container)
      => RenderNodes.UnwrapWhere(container, n =>
           (n is RenderStyleNode style && style.SourceEnchantment != null)
        || (n is RenderHookNode hook && hook.SourceEnchantment != null));
  }
}

using System;
using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A registered, persistent interaction: a <c>(click:)</c>/<c>(mouseover:)</c>
  /// -family macro's target query plus everything needed to re-wrap its matches
  /// and fire on event. The interaction analogue of <see cref="Enchantment"/>
  /// — held on <see cref="MacroContext.Interactions"/> and re-applied by
  /// <see cref="InteractionPass"/> after the body render and after every
  /// dispatch, so a target declared <em>after</em> the macro (or created by a
  /// click-deferred hook) is still caught. Mirrors reference Harlowe, which
  /// models clicks/hovers as enchantments refreshed whenever the tree changes.
  ///
  /// <para>
  /// Armed entries are indexed by region id in
  /// <see cref="MacroContext.ClickHandlers"/>; when the host reports an event,
  /// <see cref="StorySession.DispatchEvent"/> renders
  /// <see cref="RenderDeferredHook"/> (wrapped in <see cref="Styles"/>) into
  /// the hook it waits in, tagged <see cref="RenderHookNode.RevealRegionId"/>
  /// (plain macros), or into every target of its <see cref="Revisions"/> (combos —
  /// its own string-occurrence targets found by their
  /// <see cref="RenderHookNode.SourceRegionId"/> tag). Single-use unless <see cref="Once"/> is false
  /// (<c>(click-rerun:)</c>).
  /// </para>
  /// </summary>
  public class Interaction
  {
    /// <summary>The hook-name query, re-resolved against the live tree each pass. Null when <see cref="StringTarget"/> is set.</summary>
    public HookNameValue Target;

    /// <summary>Literal prose to match (<c>(click: "gold")</c>). Each occurrence is wrapped as an armed region per pass. Null when <see cref="Target"/> is set.</summary>
    public string StringTarget;

    /// <summary>
    /// True for the <c>(link:)</c>-family macros (and <c>(link-undo:)</c>),
    /// which are <em>self-armed</em>: the target is the label the macro
    /// planted, resolved each pass by its
    /// <see cref="RenderHookNode.LabelRegionId"/> tag rather than by query.
    /// <see cref="Target"/> and <see cref="StringTarget"/> are null.
    /// </summary>
    public bool LabelTarget;

    /// <summary>True for a <c>(link-rerun:)</c>, whose label stays when the rest of its hook is replaced.</summary>
    internal bool KeepsLabel;

    /// <summary>Which event kind the engine reports for this region.</summary>
    public InteractionKind Kind;

    /// <summary>A link's text, for one that shows only once the links before it are used, or again after a click. Null without <see cref="Links"/>.</summary>
    internal string Label;

    /// <summary>True when <see cref="Label"/> shows as written.</summary>
    internal bool LabelIsVerbatim;

    /// <summary>The links of the same changer that aren't used yet, first to last, which every interaction of it shares. Null when it has none.</summary>
    internal List<Interaction> Links;

    /// <summary>True for a link that a false condition, or a click in the same changer, leaves nothing to show.</summary>
    internal bool ShowsNothing;

    /// <summary>
    /// Where the deferred hook goes: <c>(click-replace:)</c>'s target, and those
    /// of the revisions composed with it. Null for the plain macros, whose hook
    /// reveals at the macro's own position — the node tagged
    /// <see cref="RenderHookNode.RevealRegionId"/> that <see cref="Changer"/>
    /// planted when the changer applied.
    /// </summary>
    internal List<RevisionSpec> Revisions;

    /// <summary>
    /// False for <c>(click-rerun:)</c>, <c>(link-repeat:)</c>, and
    /// <c>(link-rerun:)</c>: the interaction survives dispatch and re-renders
    /// the deferred hook per activation (reference's <c>once: false</c>).
    /// </summary>
    public bool Once = true;

    /// <summary>
    /// How each activation's render splices into the reveal anchor(s): Append
    /// accumulates/fills (plain click, <c>(link-reveal:)</c>,
    /// <c>(link-repeat:)</c>), Replace overwrites the previous content, and
    /// the label in it unless a <c>(link-rerun:)</c> keeps it.
    /// </summary>
    public RevisionMode RevealMode = RevisionMode.Append;

    /// <summary>
    /// Passage to navigate to on fire — the <c>(click-goto:)</c>/<c>(mouseover-goto:)</c>/
    /// <c>(mouseout-goto:)</c> commands. When set, the dispatch navigates via
    /// <see cref="StorySession.Goto"/> instead of rendering deferred content
    /// (reference's <c>enchantDesc.goto</c> branch: "instead of filling the
    /// target with the source", <c>Engine.goToPassage</c>). Null for the
    /// changer family and the undo commands.
    /// </summary>
    public string GotoPassage;

    /// <summary>For <c>(link-reveal-goto:)</c>, the passage to go to once the hook has run, unless the hook moved the story itself. Null for any other.</summary>
    internal string ThenGoto;

    /// <summary>
    /// True for the <c>(click-undo:)</c>/<c>(mouseover-undo:)</c>/<c>(mouseout-undo:)</c>
    /// commands: the dispatch undoes the current turn and re-renders the restored
    /// one instead of rendering deferred content (reference's
    /// <c>enchantDesc.undo</c> branch).
    /// </summary>
    public bool Undo;

    /// <summary>True for a <c>(link-fullscreen:)</c>, which asks the host for the change.</summary>
    internal bool TogglesFullscreen;

    /// <summary>True when activating it does nothing any more: a <c>(seq-link:)</c> that has reached its end and been shown again by its <c>2bind</c>.</summary>
    internal bool Inert;

    /// <summary>The passage transitions attached to a <see cref="GotoPassage"/>, <see cref="ThenGoto"/> or <see cref="Undo"/>. Null for <c>(link-undo:)</c>, whose link's layers carry them.</summary>
    internal PassageMove Move;

    /// <summary>
    /// <c>(link-undo:)</c>'s second string, or null without one: what replaces
    /// its label when <c>(forget-undos:)</c> erases the last turn that could be
    /// undone (<see cref="Macros.LinkUndoMacro.ShowAlternatives"/>).
    /// </summary>
    public string UndoAlternative;

    /// <summary>
    /// Composed style layers for the <em>deferred content</em> (outermost =
    /// first layer): <c>(text-style:"bold")+(click: ?a)[x]</c> bolds the
    /// revealed <c>x</c>, not the armed region — reference applies the
    /// descriptor's styles when the event's <c>renderInto</c> runs. The armed
    /// region is styled by <see cref="ArmChanger"/>/<see cref="ArmLambda"/>.
    /// For <c>(link-undo:)</c>, those of <see cref="UndoAlternative"/>.
    /// </summary>
    public List<StyleSpec> Styles;

    /// <summary>The name a <c>(hook:)</c> gives each hook the deferred content goes in, or null.</summary>
    internal string HookName;

    /// <summary>The <c>(enchant-in:)</c> family's enchantments for each hook the deferred content goes in.</summary>
    internal List<Enchantment> InnerEnchantments;

    /// <summary>The <c>(for:)</c> loops the hook runs in, or null. Without <see cref="Revisions"/>, <see cref="RenderDeferredHook"/> runs all their passes.</summary>
    internal List<IterationSpec> Loops;

    /// <summary>Optional second-argument changer styling the armed region while it waits; cloned style layers re-wrap every pass.</summary>
    public Changer ArmChanger;

    /// <summary>Optional second-argument <c>via</c> lambda producing the armed-region changer per match (1-based <c>pos</c>), as in <c>(enchant:)</c>.</summary>
    public LambdaValue ArmLambda;

    /// <summary>Renders the deferred hook into a given output on dispatch.</summary>
    public Action<IRenderOutput> RenderDeferredHook;

    /// <summary>For a link that a false condition leaves nothing to show, what its hook hides once the link has been used. Null for any other.</summary>
    internal Rendering.HiddenHookContent HiddenOnceUsed;

    /// <summary>The temp scopes in view when this was armed (<see cref="IVariableStore.CaptureScopeChain"/>), which the deferred hook runs in. Null for one built without a variable store.</summary>
    public object TempScopes;

    /// <summary>
    /// Region id, allocated once when the interaction is recorded and kept
    /// stable across passes — so an id the host already holds from a prior
    /// <see cref="RenderResult"/> keeps resolving to the same interaction.
    /// </summary>
    public string RegionId;

    /// <summary>The id its hook is tagged with, when that's the region of another interaction of the same changer. Null for its own.</summary>
    internal string HookRegionId;

    /// <summary>When its macro ran, among the page's enchantments and interactions: a later one's wraps go inside an earlier one's.</summary>
    internal long Order;
  }

  /// <summary>
  /// Runs the registered interactions over a finished render tree — the
  /// interaction analogue of <see cref="EnchantmentPass"/>. Invoked after the
  /// main render and again after every dispatch, so an interaction catches
  /// hooks declared after the macro and content spliced in by a click event.
  ///
  /// <para>
  /// Idempotent by construction: <see cref="Update"/> first <see cref="StripWraps"/>
  /// — removes every interactive wrap, region-tagged style node, and
  /// region-tagged string-occurrence hook wrap — then re-wraps each live
  /// interaction fresh and re-registers its handler. So running the pass any
  /// number of times leaves a single correct application, regardless of how
  /// the tree mutated between passes. A consumed interaction (removed from the
  /// list on dispatch) simply stops being re-wrapped, which is the single-use
  /// semantics — and how a fired <c>(click:)</c>'s targets lose their armed
  /// styling.
  /// </para>
  /// </summary>
  public static class InteractionPass
  {
    /// <summary>
    /// Strip prior wraps, then re-resolve and re-wrap every interaction in
    /// <paramref name="interactions"/> against <paramref name="root"/>, rebuilding
    /// <paramref name="clickHandlers"/> from scratch. <paramref name="ctx"/>
    /// supplies the store and invoker for armed-region <c>via</c>-lambda
    /// evaluation; when null, lambda-styled interactions still arm, just
    /// unstyled. Null-safe; tolerant of malformed entries.
    /// </summary>
    public static void Update(RenderRoot root, IReadOnlyList<Interaction> interactions, Dictionary<string, Interaction> clickHandlers, MacroContext ctx = null)
    {
      if (root == null || interactions == null || clickHandlers == null) return;

      StripWraps(root);
      TargetWraps.GatherPage(root);
      clickHandlers.Clear();

      // Each region is placed among its target's other wraps by when its
      // macro ran (TargetWraps), so a later interaction or enchantment on the
      // same target sits inside it: reference's wraps go "outward-to-inward
      // first-to-last" (`generalEnchantmentEvent` in ts/macrolib/enchantments.ts).
      var parents = new NodeParents(root);

      for (int i = 0; i < interactions.Count; i++)
      {
        var interaction = interactions[i];
        if (interaction == null) continue;

        // A (link:)-family interaction is self-armed: its target is the label
        // it planted, resolved by tag. Otherwise: string occurrences are
        // wrapped fresh (StripWraps unwound the previous pass's), tagged with
        // the region id so the next strip finds them — and so the dispatch can
        // resolve a combo's targets by tag.
        IReadOnlyList<RenderNode> targets;
        if (interaction.LabelTarget)
        {
          if (ctx != null && !ctx.TrySpendOnTargetWalk(root))
          {
            ctx.ShowTargetWalkRefusal(root);
            continue;
          }
          var labels = new List<RenderNode>();
          RenderNodes.CollectWhere(root,
            n => n is RenderHookNode h && h.LabelRegionId == interaction.RegionId, labels);
          targets = labels;
        }
        else
        {
          targets = EnchantmentPass.ResolveTargets(root, interaction.Target, interaction.StringTarget,
            wrap => wrap.SourceRegionId = interaction.RegionId, ctx);
        }
        if (targets == null) continue;

        bool wrappedAny = false;
        int pos = 0;
        bool lambdaFailed = false;
        for (int j = 0; j < targets.Count; j++)
        {
          if (!(targets[j] is IRenderContainer container)) continue;

          // Reference never arms completely empty hooks or links (`[]<foo|`
          // gets no <tw-enchantment> — the `:empty` filter), and they don't
          // advance pos. The page's element always holds the passage's, so
          // it's never empty.
          bool page = ReferenceEquals(targets[j], root);
          if (!page && !EnchantmentPass.IsMatchedText(targets[j]) && RenderNodes.IsEmpty(container)) continue;
          pos++;

          // Armed-region styling: the fixed second-arg changer, or the changer
          // its via-lambda produces for this match. A lambda failure replaces
          // the match with the in-prose error and stops producing styles for
          // the rest of the scope, but later matches still arm — and the next
          // pass retries the lambda against the surviving matches. Both are
          // deliberate: reference's enchantScope() nulls only a destructured
          // local `lambda` on failure, so each updateEnchantments() re-runs
          // the stored one, eating one more string occurrence per update.
          // This pass-local flag reproduces exactly that.
          Changer armChanger = interaction.ArmChanger;
          if (interaction.ArmLambda != null)
          {
            armChanger = null;
            if (!lambdaFailed && ctx != null)
            {
              armChanger = EnchantmentPass.EvaluateViaLambda(root, interaction.ArmLambda,
                interaction.Target, interaction.StringTarget, j + 1, pos, ctx, targets[j], out lambdaFailed);
              // The match is now the error node, so don't arm it.
              if (lambdaFailed) continue;
            }
          }

          // Each wrap gets its own InteractiveRegion instance (sharing the id
          // and kind) so a later in-place mutation on one match's region can't
          // propagate to its siblings; matching identity is the id string.
          var interactiveNode = new RenderInteractiveNode
          {
            Region = new InteractiveRegion
            {
              Id = interaction.RegionId,
              Kind = armChanger?.Action ?? interaction.Kind,
              WholePage = page,
              IsLink = interaction.LabelTarget
            }
          };

          // The armed-region style layers go around the interactive node, in
          // one node tagged with the region id so StripWraps removes it
          // alongside the interactive node next pass.
          RenderNode wrapped = interactiveNode;
          var armStyles = armChanger?.GetStyleLayers(passageLink: TargetWraps.InPassageLink(parents, targets[j]));
          if (armStyles != null && armStyles.Count > 0)
          {
            var styleNode = Changer.StyleNodeFor(armStyles, null);
            styleNode.SourceRegionId = interaction.RegionId;
            if (page) EnchantmentPass.MarkWholePage(styleNode);
            styleNode.Children.Add(wrapped);
            wrapped = styleNode;
          }

          if (interaction.LabelTarget)
          {
            // A (link:) label is its own region, as reference's <tw-link> is,
            // so the region goes inside it, around its contents, and a wrap of
            // ?link goes around both.
            interactiveNode.Children.AddRange(container.Children);
            container.Children.Clear();
            container.Children.Add(wrapped);
            wrappedAny = true;
          }
          else
          {
            // A hook or a link is wrapped node and all, and the page inside
            // its page-wide wraps; StripWraps hoists the target back out.
            if (TargetWraps.Place(root, parents, targets[j], wrapped, interactiveNode, interaction.Order))
              wrappedAny = true;
          }
        }

        // No match wrapped → no event can fire, so don't register a stale
        // handler. A later pass (once the target exists) registers it.
        if (wrappedAny)
          clickHandlers[interaction.RegionId] = interaction;
      }
    }

    /// <summary>The ids of the links whose labels are in <paramref name="root"/>.</summary>
    internal static HashSet<string> LabelsIn(RenderRoot root)
    {
      var labels = new List<RenderNode>();
      RenderNodes.CollectWhere(root, n => n is RenderHookNode h && h.LabelRegionId != null, labels);
      var ids = new HashSet<string>();
      for (int i = 0; i < labels.Count; i++) ids.Add(((RenderHookNode)labels[i]).LabelRegionId);
      return ids;
    }

    /// <summary>Takes the region and its styles off the label of a link that has been used, which a dialog in its hook can show before the next pass.</summary>
    internal static void Disarm(RenderHookNode label, string regionId)
    {
      if (label.Children.Count != 1) return;
      var armed = label.Children[0];
      if (armed is RenderStyleNode style && style.SourceRegionId == regionId && style.Children.Count == 1) armed = style.Children[0];
      if (!(armed is RenderInteractiveNode region) || region.Region?.Id != regionId) return;
      label.Children.Clear();
      label.Children.AddRange(region.Children);
    }

    /// <summary>
    /// Makes the links in a page that a dialog has stopped look like links. A
    /// render gives them their regions at its end, which this one hasn't come to,
    /// and a page under a dialog takes no clicks.
    /// </summary>
    internal static void ShowLinks(RenderRoot root)
    {
      var labels = new List<RenderNode>();
      RenderNodes.CollectWhere(root, n => n is RenderHookNode h && h.LabelRegionId != null && h.Children.Count > 0, labels);
      for (int i = 0; i < labels.Count; i++)
      {
        var label = (RenderHookNode)labels[i];
        if (label.Children.Count == 1 && (label.Children[0] is RenderInteractiveNode
          || label.Children[0] is RenderStyleNode style && style.SourceRegionId == label.LabelRegionId)) continue;
        var region = new RenderInteractiveNode
        {
          Region = new InteractiveRegion { Id = label.LabelRegionId, Kind = InteractionKind.Click, IsLink = true }
        };
        region.Children.AddRange(label.Children);
        label.Children.Clear();
        label.Children.Add(region);
      }
    }

    /// <summary>
    /// Remove every <see cref="RenderInteractiveNode"/>, every
    /// <see cref="RenderStyleNode"/> tagged with a non-null
    /// <see cref="RenderStyleNode.SourceRegionId"/>, and every string-occurrence
    /// <see cref="RenderHookNode"/> tagged likewise from
    /// <paramref name="container"/>, hoisting their children in place — the
    /// id-agnostic generalization of the former per-id unwrap sweep. Recurse
    /// first so descendants are processed before this level's list is rebuilt
    /// (symmetric with <see cref="EnchantmentPass.Disenchant"/>).
    /// </summary>
    public static void StripWraps(IRenderContainer container)
      => RenderNodes.UnwrapWhere(container, n =>
           n is RenderInteractiveNode
        || (n is RenderStyleNode sn && sn.SourceRegionId != null)
        || (n is RenderHookNode hn && hn.SourceRegionId != null));
  }
}

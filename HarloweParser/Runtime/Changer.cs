using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime
{
  /// <summary>
  /// A composable rendering transformation. Returned by changer macros
  /// (<c>(text-style: "bold")</c>, <c>(for: each _x, ...$xs)</c>, etc.);
  /// combined via <see cref="Compose"/> when the <c>+</c> operator joins two
  /// changers; applied by <see cref="BodyRenderer"/> when the changer sits
  /// in front of an attached hook.
  ///
  /// <para>Internally a Changer is a flat list of <see cref="IChangerPatch"/>
  /// patches. <see cref="Apply"/> walks the patches against a fresh
  /// <see cref="HookDescriptor"/> to build up the full rendering instruction
  /// (styles, iteration, future fields), then executes against the finished
  /// descriptor. Matches the descriptor-patch architecture of the reference
  /// Harlowe runtime — every changer kind drops in by adding a patch type
  /// and an executor branch without re-breaking Apply's signature.</para>
  ///
  /// <para>The styling shape is engine-agnostic: a style layer is described
  /// by a <see cref="StyleSpec"/>, not an HTML snippet. Engine integrations
  /// translate one spec to whatever their text renderer accepts. Use
  /// <see cref="HtmlRenderOutput"/> for the HTML mapping.</para>
  ///
  /// <para>Changers stay opaque values — they don't render visibly on their
  /// own. <see cref="HarloweValue.ToHarloweString()"/> prints them as
  /// <c>[A (text-style:) changer]</c>, mirroring reference's
  /// <c>print()</c> in <c>ts/datatypes/changer.ts</c>.</para>
  /// </summary>
  public class Changer
  {
    private readonly List<IChangerPatch> _patches;

    /// <summary>
    /// The Harlowe source that created this changer — <c>(text-style:"bold")</c>,
    /// or <c>(text-style:"bold")+(text-colour:"red")</c> for a composed one. Stamped
    /// by the <see cref="ExpressionEvaluator"/> at the macro-call and <c>+</c>-compose
    /// sites (reference keeps <c>macroName</c>+<c>params</c> and regenerates source the
    /// same way in <c>changer.ts</c>'s <c>TwineScript_ToSource</c>). Travels with the
    /// value, so a changer read back from a <c>$var</c> keeps its creation-time source —
    /// which is how <see cref="HarloweValue.ToSource()"/> serialises it. Null when
    /// unstamped or composed from an unstamped operand: such a changer has no source
    /// form and can't be saved (the save fails loudly).
    /// </summary>
    public string Source;

    /// <summary>
    /// The calls this changer was made from, each a canonical macro name with its
    /// arguments as reference stores them, which is what <c>(source:)</c> shows.
    /// A composed changer holds its operands' calls in order. Kept apart from
    /// <see cref="Source"/>, the save form, because the two print some values
    /// differently, and recorded even when <see cref="Source"/> can't be, as for a
    /// changer holding Infinity. Null when unknown.
    /// </summary>
    internal List<ChangerCall> Calls;

    /// <summary>See <see cref="WithTransitionDeferred"/>.</summary>
    private bool _transitionDeferred;

    private Changer(List<IChangerPatch> patches)
    {
      _patches = patches;
    }

    /// <summary>
    /// Construct a changer that adds one styling layer to the descriptor.
    /// Most style changer macros call this once with the spec describing
    /// what they want around the hook content (e.g. <c>new StyleSpec { Bold = true }</c>).
    /// </summary>
    public static Changer FromStyle(StyleSpec style)
      => new Changer(new List<IChangerPatch> { new StylePatch { Style = style ?? new StyleSpec() } });

    /// <summary>A changer setting the transition fields given in <paramref name="fields"/>, merged with any others in the same composition.</summary>
    public static Changer FromTransition(StyleSpec fields)
      => new Changer(new List<IChangerPatch> { new TransitionPatch { Fields = fields ?? new StyleSpec() } });

    /// <summary>Construct a changer for <c>(action:)</c>.</summary>
    public static Changer FromAction(InteractionKind kind) => new Changer(new List<IChangerPatch> { new ActionPatch { Kind = kind } });

    /// <summary>What its <c>(action:)</c> has the player do to a link, or null without one.</summary>
    internal InteractionKind? Action => BuildDescriptor().Action;

    /// <summary>
    /// Construct a changer that wraps a hook in a per-item iteration. The
    /// renderer reads the descriptor's <see cref="IterationSpec"/> and runs
    /// the hook contents once per item, with the lambda's parameter bound to
    /// that item; <c>it</c> is the last item throughout, as reference's lambda
    /// has set it to each item before the hook renders. Used by <c>(for:)</c>.
    /// </summary>
    public static Changer FromIteration(IterationSpec iteration)
      => new Changer(new List<IChangerPatch> { new IterationPatch { Iteration = iteration } });

    /// <summary>
    /// Construct a revision changer (<c>(replace:)</c> / <c>(append:)</c> /
    /// <c>(prepend:)</c>) over one spec per target — the macros are variadic.
    /// When applied, the changer renders its hook into every node each target
    /// resolves to in the live render tree, instead of rendering inline — see
    /// <see cref="Apply"/>.
    /// </summary>
    public static Changer FromRevision(List<RevisionSpec> revisions)
      => new Changer(new List<IChangerPatch> { new RevisionPatch { Revisions = revisions } });

    /// <summary>
    /// Construct an interaction changer (<c>(click:)</c>, <c>(mouseover-append:)</c>,
    /// …). When applied, the changer records a persistent <see cref="Interaction"/>
    /// (and, for plain non-combo macros, plants the reveal anchor the dispatch
    /// fills); <see cref="InteractionPass"/> wraps every match of the spec's
    /// target in a <see cref="RenderInteractiveNode"/> and indexes the armed
    /// interaction in <see cref="MacroContext.ClickHandlers"/> by its region id
    /// — see <see cref="Apply"/>.
    /// </summary>
    public static Changer FromInteraction(InteractionSpec interaction)
      => new Changer(new List<IChangerPatch> { new InteractionPatch { Interaction = interaction } });

    /// <summary>
    /// Construct a conditional changer (<c>(if:)</c>/<c>(unless:)</c>/
    /// <c>(else-if:)</c>/<c>(else:)</c>): a single <see cref="ConditionalPatch"/>
    /// that ANDs its decision into <see cref="HookDescriptor.Enabled"/>, so
    /// <c>(if: $cond) + (text-style: "bold")</c> composes like any other changer
    /// (reference's <c>new Changer(`if`, [expr])</c>).
    /// </summary>
    public static Changer FromConditional(ConditionalKind kind, bool value)
      => new Changer(new List<IChangerPatch> { new ConditionalPatch { Kind = kind, Value = value } });

    /// <summary>
    /// Construct the changer <c>(else:)</c>/<c>(else-if:)</c> return: their
    /// decision is baked from the pairing state at call time, so the result is
    /// an <see cref="ConditionalKind.If"/>-kind patch pre-stamped with the
    /// equivalent <c>(if:)</c> source. Baking the kind too keeps the stored
    /// changer structurally identical to what a save/load re-evaluates it into
    /// (a natural <c>(else:)</c> stamp would error on load, where no pairing is
    /// in scope — reference's <c>toSource()</c> emits a bare <c>(else:)</c> and
    /// has that exact problem).
    /// </summary>
    public static Changer FromBakedConditional(bool show) => FromBakedConditional(show, "else");

    /// <summary>
    /// As <see cref="FromBakedConditional(bool)"/>, naming the macro that made it,
    /// <c>else</c> or <c>elseif</c>, for <c>(source:)</c>. Reference keeps that
    /// name with the outcome, <c>new Changer(`else`, [lastHookShown === false])</c>,
    /// so it shows as <c>(else:true)</c>.
    /// </summary>
    internal static Changer FromBakedConditional(bool show, string macroName)
    {
      var changer = FromConditional(ConditionalKind.If, show);
      changer.Source = show ? "(if:true)" : "(if:false)";
      changer.Calls = new List<ChangerCall> { new ChangerCall(macroName, new List<HarloweValue> { HarloweValue.OfBool(show) }) };
      return changer;
    }

    /// <summary>
    /// The canonical name of the macro at this changer's front, as reference's
    /// <c>print()</c> and <c>objectName</c> name it: <c>text-colour</c> for a
    /// <c>(colour:)</c>, <c>else</c> for an <c>(else:)</c>. Null when unknown.
    /// The unattached-changer error and the printed form use it.
    /// </summary>
    internal string DisplayName
    {
      get
      {
        if (Calls != null && Calls.Count > 0) return Calls[0].Name;
        string front = FrontMacroName;
        return front != null ? MacroNames.CanonicalChangerName(front) : null;
      }
    }

    /// <summary>True when a <c>(verbatim:)</c> is part of this changer.</summary>
    internal bool IsVerbatim => BuildDescriptor().Verbatim;

    /// <summary>True when a <c>(collapse:)</c> is part of this changer.</summary>
    internal bool Collapses => BuildDescriptor().Collapses;

    /// <summary>The name a <c>(hook:)</c> in this changer gives its hook, whether or not the changer shows it, or null.</summary>
    internal string HookName => BuildDescriptor().HookName;

    /// <summary>
    /// The macro name at the front of <see cref="Source"/>, "if" for
    /// <c>(if:true)+(text-style:"bold")</c>, or null when unstamped: the head
    /// of the save form, which for a baked <c>(else:)</c> is <c>if</c>. See
    /// <see cref="DisplayName"/> for the name reference shows.
    /// </summary>
    public string FrontMacroName
    {
      get
      {
        if (Source == null || Source.Length < 3 || Source[0] != '(') return null;
        int colon = Source.IndexOf(':');
        return colon > 1 ? Source.Substring(1, colon - 1) : null;
      }
    }

    /// <summary>
    /// Whether this changer may be given to <c>(change:)</c>/<c>(enchant:)</c>:
    /// false when any patch is a revision or interaction — those describe how to
    /// <em>produce</em> content, which makes no sense against already-rendered
    /// targets. The analogue of reference Harlowe's <c>canEnchant</c> flag on
    /// <c>ts/datatypes/changer.ts</c> (set false for the revision/interaction/link
    /// macros, ANDed on compose — our derived form ANDs for free because
    /// <see cref="Compose"/> concatenates patch lists).
    /// </summary>
    public bool CanEnchant
    {
      get
      {
        for (int i = 0; i < _patches.Count; i++)
          if (_patches[i] is RevisionPatch || _patches[i] is InteractionPatch) return false;
        return true;
      }
    }

    /// <summary>The one layer this changer's styles come to, or null when it does anything besides styling its hook. A button isn't a style in reference, but a class.</summary>
    internal StyleSpec StyleAlone()
    {
      for (int i = 0; i < _patches.Count; i++)
        if (!(_patches[i] is ClearStylesPatch) && !(_patches[i] is StylePatch style && style.Style?.Button == null && style.Style?.Hover == null)) return null;
      var styles = GetStyleLayers();
      return styles.Count == 0 ? new StyleSpec() : styles[0];
    }

    /// <summary>False when a condition in this changer, or <c>(hidden:)</c>, hides whatever it's attached to.</summary>
    internal bool IsEnabled => BuildDescriptor().Enabled;

    /// <summary>True when this changer makes content appear on a click or hover.</summary>
    internal bool HasInteraction => BuildDescriptor().Interaction != null;

    /// <summary>True when this changer renders its hook into other hooks: a <c>(replace:)</c>, <c>(append:)</c> or <c>(prepend:)</c>.</summary>
    internal bool HasRevision => BuildDescriptor().Revisions.Count > 0;

    /// <summary>True for the <c>(link:)</c> family, whose label takes the attached hook's place.</summary>
    internal bool HasLinkInteraction => BuildDescriptor().Interaction?.LinkText != null;

    /// <summary>
    /// This changer without <c>(output:)</c>, for the command it makes, as
    /// reference's <c>CustomCommand</c> constructor splices it out, so the
    /// first changer left is the one whose error the command shows. The
    /// source is kept, for saving the command.
    /// </summary>
    internal Changer WithoutOutputPatch()
    {
      if (!HasOutputPatch) return this;
      var kept = new List<IChangerPatch>(_patches.Count);
      for (int i = 0; i < _patches.Count; i++)
        if (!(_patches[i] is OutputPatch)) kept.Add(_patches[i]);
      return new Changer(kept) { Source = Source, Calls = Calls };
    }

    /// <summary>This changer without what changes how its hook looks, for a command that shows nothing where it is.</summary>
    internal Changer WithoutStyles()
    {
      var kept = new List<IChangerPatch>(_patches.Count);
      for (int i = 0; i < _patches.Count; i++)
        if (!(_patches[i] is StylePatch || _patches[i] is ClearStylesPatch || _patches[i] is InnerEnchantmentPatch || _patches[i] is TransitionPatch || _patches[i] is CollapsePatch || _patches[i] is HookNamePatch))
          kept.Add(_patches[i]);
      return new Changer(kept);
    }

    /// <summary>True when <c>(output:)</c> is part of this changer, so an attached hook becomes a custom macro's output instead of rendering.</summary>
    internal bool HasOutputPatch
    {
      get
      {
        for (int i = 0; i < _patches.Count; i++)
          if (_patches[i] is OutputPatch) return true;
        return false;
      }
    }

    /// <summary>
    /// Construct a changer from a fixed sequence of patches. Used by macros
    /// that need to express more than one patch in a single produced changer —
    /// e.g. <c>(text-style: "none", "bold")</c> emits a
    /// <see cref="ClearStylesPatch"/> followed by a <see cref="StylePatch"/>.
    /// Most macros should prefer the single-patch factories above.
    /// </summary>
    public static Changer FromPatches(params IChangerPatch[] patches)
      => new Changer(new List<IChangerPatch>(patches ?? new IChangerPatch[0]));

    /// <summary>
    /// The most patches one changer may hold. A changer added to itself
    /// doubles, so without a limit a few dozen <c>+</c>s exhaust memory. This
    /// is ten doublings, far beyond any changer written out, and enough for a
    /// story that adds a style on every visit.
    /// </summary>
    internal const int MaxPatches = 1024;

    /// <summary>The in-prose error for a composition past <see cref="MaxPatches"/>.</summary>
    internal const string TooManyPatchesMessage =
      "I can't combine these changers, because the result would have more than 1024 parts.";

    /// <summary>True when composing this with <paramref name="other"/> stays within <see cref="MaxPatches"/>.</summary>
    internal bool CanCompose(Changer other)
      => other == null || _patches.Count + other._patches.Count <= MaxPatches;

    /// <summary>
    /// This changer for the link that <c>(link-show:)</c> or
    /// <c>(link-undo:)</c> draws, which reference gives
    /// <c>transitionDeferred</c>: its <c>(transition:)</c> plays on what the
    /// link reveals, or what takes its place, instead. A <c>(click:)</c> or
    /// hover macro in it that shows the link later does play it, as its event
    /// clears the flag.
    /// </summary>
    internal Changer WithTransitionDeferred() => new Changer(_patches) { _transitionDeferred = true };

    /// <summary>The layer of its <c>(transition:)</c> alone, for what takes the place of a link drawn with <see cref="WithTransitionDeferred"/>. Empty without one.</summary>
    internal List<StyleSpec> TransitionLayers()
    {
      var layers = BuildDescriptor().Styles;
      layers.RemoveAll(layer => layer.Transition == null);
      return layers;
    }

    /// <summary>
    /// Compose this changer with <paramref name="other"/>, producing a new
    /// changer whose patch list is <c>this</c>'s followed by
    /// <paramref name="other"/>'s. Reading order: <c>A + B</c> means A's
    /// patches run before B's against the shared descriptor — so where both set
    /// the same style, B's wins. Matches left-to-right authoring order in
    /// source. It doesn't check <see cref="MaxPatches"/>: the story's own
    /// compositions do that first, and a host composing in code chooses its
    /// own sizes.
    /// </summary>
    public Changer Compose(Changer other)
    {
      if (other == null) return this;
      var combined = new List<IChangerPatch>(_patches.Count + other._patches.Count);
      combined.AddRange(_patches);
      combined.AddRange(other._patches);
      var composed = new Changer(combined);
      if (Calls != null && other.Calls != null)
      {
        composed.Calls = new List<ChangerCall>(Calls.Count + other.Calls.Count);
        composed.Calls.AddRange(Calls);
        composed.Calls.AddRange(other.Calls);
      }
      return composed;
    }

    /// <summary>
    /// Build the descriptor from this changer's patches and execute against
    /// it. <paramref name="renderHook"/> renders the attached hook's content
    /// into whatever <see cref="IRenderOutput"/> it is handed — usually
    /// <paramref name="output"/> itself, but for a revision changer a builder
    /// for each target's placeholder.
    ///
    /// <list type="bullet">
    /// <item><b>Revision</b> (<see cref="RevisionSpec"/> list): resolve every
    /// target against the live render tree, then render the hook into a
    /// placeholder in each (<see cref="RenderInPlace"/>). With iteration, once
    /// per pass.</item>
    /// <item><b>Interaction</b> (<see cref="InteractionSpec"/>): keep the hook
    /// for the click, and show a link's label where the changer is.</item>
    /// <item><b>Iteration</b> (<see cref="IterationSpec"/>): loop, binding
    /// the parameter per item and rendering the hook again for each.</item>
    /// <item><b>Styles</b>: emitted once, around every pass.</item>
    /// </list>
    ///
    /// <para>However many changers were composed, their styles are one layer,
    /// since Harlowe puts them all on the hook's one element. A transition is a
    /// second layer inside it, and on a hook of its own one for each pass.</para>
    ///
    /// <para>
    /// <paramref name="ctx"/> is only required when iteration is in play —
    /// pure style and revision changers can pass null. A temp loop variable
    /// lives in a per-iteration scope (<see cref="IVariableStore.PushTempScope"/>)
    /// and a story one in a binding (<see cref="IVariableStore.PushBinding"/>),
    /// so both are restored even on early hook exit.
    /// </para>
    ///
    /// <para>Returns whether the descriptor was <em>enabled</em>: false when a
    /// composed conditional (<see cref="ConditionalPatch"/>) suppressed the hook,
    /// in which case nothing renders and nothing registers. The renderer feeds
    /// this into the <c>(else:)</c> pairing (reference's <c>lastHookShown</c>).</para>
    /// </summary>
    public bool Apply(IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx = null)
      => Run(output, renderHook, ctx, false, false, null);

    /// <summary>As <see cref="Apply"/>, with the hook's element, when <see cref="NeedsOwnHook"/> says it takes one.</summary>
    internal bool ApplyToHook(IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, OwnHook own)
      => Run(output, renderHook, ctx, false, false, own);

    /// <summary>
    /// Whether something in it parts the hook's element from its contents: a
    /// revision or a click on another hook renders them elsewhere, a link or a
    /// (for:) loop puts something else in the element, or several of them, and
    /// a transition is on the contents alone.
    /// </summary>
    internal bool NeedsOwnHook
    {
      get
      {
        var descriptor = BuildDescriptor();
        return descriptor.Interaction != null || descriptor.Revisions.Count > 0 || descriptor.Iteration != null || descriptor.Transition?.Transition != null;
      }
    }

    /// <summary>
    /// As <see cref="Apply"/>, for a command or a link, which has no hook of its
    /// own. <paramref name="aroundLink"/> says it's a passage link or a
    /// <c>(link-undo:)</c>'s link, whose transition layer also holds its passage
    /// transition: see <see cref="StyleSpec.PassageLink"/>.
    /// </summary>
    public bool ApplyToCommand(IRenderOutput output, System.Action<IRenderOutput> renderCommand, MacroContext ctx, bool aroundLink)
      => Run(output, renderCommand, ctx, aroundLink, true, null);

    private bool Run(IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, bool aroundLink, bool aroundCommand, OwnHook own)
    {
      var descriptor = ForRun(ctx, out string error).BuildDescriptor(aroundLink);
      // The error a (for:) first in the composition gave shows where the
      // changer is, and the hook renders after it, as reference's section
      // renders the error its changer's run returns and then the hook.
      if (error != null) output.Error(error);

      // A conditional in the composition disabled the hook: render nothing. In
      // 3.3.9 that doesn't stop a link or a (click:) after it from waiting: a
      // used (link:) then shows nothing, and a (click:) shows the hook anyway.
      if (!descriptor.Enabled && descriptor.Interaction == null) return false;
      // Only a command that shows a link of its own heeds it.
      if (aroundCommand && (aroundLink || _transitionDeferred) && descriptor.Action != null) descriptor.Styles.Add(new StyleSpec { LinkAction = descriptor.Action });
      return Execute(descriptor, output, renderHook, ctx, aroundCommand, own);
    }

    /// <summary>
    /// A <c>(live:)</c> or <c>(after:)</c> hook's render when its time comes:
    /// the rest of the changer applies, and the hook shows even if a condition
    /// in it was false, as reference's <c>runLiveHook</c> forces its descriptor
    /// enabled. <paramref name="output"/> writes into <paramref name="hook"/>,
    /// which is on <paramref name="root"/> and takes the styles itself.
    /// </summary>
    internal void ApplyLive(RenderHookNode hook, RenderRoot root, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
    {
      var descriptor = ForRun(ctx, out string error).BuildDescriptor();
      if (error != null) output.Error(error);
      if (descriptor.Interaction == null && descriptor.Revisions.Count == 0)
      {
        StyleFilled(hook, descriptor.Styles, root, ctx);
        descriptor.Styles.Clear();
      }
      Execute(descriptor, output, renderHook, ctx, false, new OwnHook(hook));
    }

    /// <summary>The enchantments it gives the hook it's attached to, from the <c>(enchant-in:)</c> family.</summary>
    internal List<Enchantment> InnerEnchantments => BuildDescriptor().InnerEnchantments;

    /// <summary>Whether its <c>(for:)</c> loop has no values, which leaves the hook empty rather than hidden.</summary>
    internal bool LoopsOverNothing
    {
      get
      {
        var loop = BuildDescriptor().Iteration;
        return loop != null && (loop.Items == null || loop.Items.Count == 0);
      }
    }

    /// <summary>What the changer's <c>(live:)</c> or <c>(after:)</c> asks for, or null when it has neither.</summary>
    internal LiveSpec Live => BuildDescriptor().Live;

    private static bool Execute(HookDescriptor descriptor, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, bool aroundCommand, OwnHook own)
    {
      var builder = output as RenderTreeBuilder;
      if (descriptor.Interaction != null && descriptor.Revisions.Count > 0)
      {
        output.Error("changers can't be combined here: (click:) and a revision each put the hook somewhere else");
        return true;
      }
      if (descriptor.Iteration != null)
      {
        if (ctx == null)
        {
          output.Error("(for:) requires a render context with a variable store");
          return true;
        }
        // With nothing to loop over, a link isn't shown either.
        if (descriptor.Interaction?.LinkText != null && (descriptor.Iteration.Items == null || descriptor.Iteration.Items.Count == 0))
        {
          own?.Plant(builder);
          return true;
        }
      }
      // A hook's transition is on its contents, so what's added to it later
      // doesn't play it, and each pass of a (for:) plays its own.
      if (own != null && builder != null && descriptor.Interaction == null && descriptor.Revisions.Count == 0)
      {
        var transition = descriptor.Styles.FindAll(layer => layer?.Transition != null);
        descriptor.Styles.RemoveAll(layer => layer?.Transition != null);
        renderHook = Inside(transition, renderHook);
      }
      // One element holds every pass, as reference's renderInto loops inside it.
      // A (click-replace:) or its kin fills its targets again for each instead.
      if (descriptor.Iteration != null && descriptor.Revisions.Count == 0 && descriptor.Interaction?.Mode == null) renderHook = EachPass(descriptor.Iteration, renderHook, ctx);

      if (descriptor.Interaction != null) RunInteraction(descriptor, output, renderHook, ctx, own);
      else if (descriptor.Revisions.Count > 0)
      {
        own?.Plant(builder);
        if (descriptor.Iteration != null) RunRevisionPasses(descriptor, output, renderHook, ctx);
        else RunRevision(descriptor, output, renderHook, ctx);
      }
      else if (builder != null && (own != null || descriptor.InnerEnchantments.Count > 0))
        RunInHook(descriptor, builder, renderHook, ctx, aroundCommand, own);
      else RunStyles(descriptor.Styles, output, renderHook, aroundCommand);
      return true;
    }

    private static System.Action<IRenderOutput> Inside(List<StyleSpec> layers, System.Action<IRenderOutput> render)
    {
      if (layers.Count == 0) return render;
      return output =>
      {
        var builder = (RenderTreeBuilder)output;
        builder.PushStyles(layers);
        render?.Invoke(builder);
        builder.PopStyle();
      };
    }

    /// <summary>Finds the targets again for each pass, as the one before can have added some.</summary>
    private static void RunRevisionPasses(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
      => EachPass(d.Iteration, into => RunRevision(d, into, renderHook, ctx), ctx)(output);

    /// <summary><paramref name="render"/>, run for each of a (for:) loop's values, which <see cref="ForRun"/> has picked already, setting <c>it</c>.</summary>
    private static System.Action<IRenderOutput> EachPass(IterationSpec iter, System.Action<IRenderOutput> render, MacroContext ctx)
      => output => RunPasses(iter, run => run(output), render, ctx);

    /// <summary>Runs a (for:) loop's passes, each through <paramref name="show"/>, which is given what a pass renders.</summary>
    internal static void RunPasses(IterationSpec iter, System.Action<System.Action<IRenderOutput>> show, System.Action<IRenderOutput> render, MacroContext ctx)
    {
      var items = iter.Items;
      for (int i = 0; items != null && i < items.Count; i++)
      {
        // A custom macro's (output-data:) or a (goto:) in the loop ends it.
        if (ctx.RenderBlocked) return;
        // Loops multiply when nested, so each pass counts toward the render's budget.
        if (!ctx.TrySpendOnSplice(MacroContext.LoopIterationCost))
        {
          show(output => output.Error(MacroContext.OverBudgetMessage));
          return;
        }
        var item = items[i];
        if (item != null && item.IsError) { show(output => output.Error(item.ErrorMessage)); continue; }
        // The iteration's own scope holds the loop variable, so a click armed
        // inside the loop still finds this iteration's value when it fires.
        // `pos` belongs to lambda clauses alone, so the hook can't read it.
        using (ctx.Store.PushTempScope())
        {
          // A temp loop variable just lives in that scope. A binding would take
          // it back out when the iteration ends, before any click could read it.
          System.IDisposable storyBinding = null;
          if (iter.ParamIsTemporary) ctx.Store.SetInCurrentScope(iter.ParamName, true, item);
          else storyBinding = ctx.Store.PushBinding(iter.ParamName, false, item);
          using (storyBinding) show(output => render?.Invoke(output));
        }
      }
    }

    /// <summary>
    /// Runs a (for:) loop's lambda over its values, as reference's (for:) runs
    /// <c>lambda.filter</c>, and gives the loop with the values it keeps. A
    /// <c>where</c> clause or a typed variable picks them; otherwise every value
    /// stays. Each run sets <c>it</c> to its value, so the hook sees the last
    /// one throughout, even when it's hidden: <c>(for: each _x, 4, 5)[(print: it)]</c>
    /// shows 55. A <c>where</c> clause leaves what it put there after a value
    /// JavaScript counts as false, so <c>(for: _x where 1 &lt; 2, 0)[(print: it)]</c>
    /// shows 1, as in 3.3.9. Null, with the <paramref name="error"/>, when the
    /// lambda fails.
    /// </summary>
    private static IterationSpec FilterLoop(IterationSpec iter, MacroContext ctx, out string error)
    {
      error = null;
      var kept = iter.Items;
      if (kept != null && Filters(iter))
      {
        kept = new List<HarloweValue>(iter.Items.Count);
        for (int i = 0; i < iter.Items.Count; i++)
        {
          var verdict = LambdaInvoker.EvalPredicate(iter.Lambda, iter.Items[i], i + 1, ctx);
          if (verdict.IsError)
          {
            error = verdict.ErrorMessage;
            return null;
          }
          if (verdict.AsBool) kept.Add(iter.Items[i]);
        }
      }
      else if (kept != null && kept.Count > 0 && ctx.Store != null)
        ctx.Store.SetIt(kept[kept.Count - 1]);
      return new IterationSpec
      {
        Lambda = iter.Lambda, Items = kept, ParamName = iter.ParamName, ParamIsTemporary = iter.ParamIsTemporary, Picked = true,
      };
    }

    /// <summary>True when the loop's lambda picks its values: a <c>where</c> clause, or a typed variable.</summary>
    private static bool Filters(IterationSpec iter)
    {
      var node = iter.Lambda?.Node;
      return node != null && (node.WhereClause != null || node.ParameterDatatype != null);
    }

    private static void RunStyles(List<StyleSpec> styles, IRenderOutput output, System.Action<IRenderOutput> renderHook, bool aroundCommand)
    {
      if (output is RenderTreeBuilder builder)
      {
        bool opened = builder.PushStyles(styles);
        if (opened) ((RenderStyleNode)builder.CurrentContainer).IsAttachedChanger = !aroundCommand;
        renderHook?.Invoke(output);
        if (opened) builder.PopStyle();
        return;
      }
      for (int i = 0; i < styles.Count; i++) output.PushStyle(styles[i]);
      renderHook?.Invoke(output);
      for (int i = styles.Count - 1; i >= 0; i--) output.PopStyle();
    }

    /// <summary>
    /// As <see cref="RunStyles"/>, for a changer that needs the hook's element:
    /// it has a (for:) loop or something from the <c>(enchant-in:)</c> family,
    /// which goes on <paramref name="own"/>, or else the hook that renders here.
    /// A command has none: its layer stands for reference's
    /// <c>&lt;tw-expression&gt;</c>, which is what its changer is on.
    /// </summary>
    private static void RunInHook(HookDescriptor d, RenderTreeBuilder builder, System.Action<IRenderOutput> renderHook, MacroContext ctx, bool aroundCommand, OwnHook own)
    {
      bool opened = builder.PushStyles(d.Styles, always: aroundCommand);
      if (opened) ((RenderStyleNode)builder.CurrentContainer).IsAttachedChanger = !aroundCommand;
      var holder = aroundCommand ? (RenderNode)builder.CurrentContainer : own?.Open(builder);
      long order = ctx?.NextWrapOrders(d.InnerEnchantments.Count) ?? 0;
      // The hook's own macros can wrap it or the page, so it's noted as it opens.
      var outer = builder.FirstHook;
      builder.FirstHook = null;
      renderHook?.Invoke(builder);
      EnchantmentPass.AddInner(d.InnerEnchantments, holder ?? builder.FirstHook, order, ctx);
      builder.FirstHook = outer;
      own?.Close(builder);
      if (opened) builder.PopStyle();
    }

    /// <summary>
    /// Execute a revision changer, following reference's
    /// <c>ChangeDescriptor.render</c>. Every target of every argument is
    /// resolved first, in the live tree (<see cref="MacroContext.LiveRoot"/>, or
    /// the output's root with no context), and then
    /// <see cref="RenderInPlace"/> renders the hook into each one. A target
    /// that isn't there means nothing renders, as in reference.
    ///
    /// <para>While the passage renders, a revision written into the page only
    /// reaches what's before its own position, after any ordinal has picked
    /// (reference's <c>before</c> filter, which applies while the passage is
    /// detached). A custom macro body isn't on the page, and reference's
    /// filter there compares nodes from separate trees, which Chromium orders
    /// by memory address: hooks made with the passage come earlier and are
    /// reached, and the wraps a text search has just made come later and
    /// aren't, so a string target from a body reaches nothing.</para>
    /// </summary>
    private static void RunRevision(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
    {
      var liveRoot = MacroContext.ResolveLiveRoot(ctx, output);
      if (liveRoot == null) return;

      var writer = output as RenderTreeBuilder;
      bool writesPage = writer != null && ReferenceEquals(writer.Root, liveRoot);
      bool passage = ctx != null && ctx.RenderingPassage;
      var position = passage && writesPage ? writer.CurrentContainer as RenderNode : null;
      bool stringsReachNothing = passage && !writesPage && ctx.CurrentCustomMacro != null;

      var targets = new List<RevisionTarget>();
      for (int s = 0; s < d.Revisions.Count; s++)
      {
        var rev = d.Revisions[s];
        if (ctx != null && !ctx.TrySpendOnTargetWalk(liveRoot))
        {
          output.Error(MacroContext.OverBudgetMessage);
          return;
        }

        if (rev.HookTarget != null)
        {
          var found = position != null
            ? HookResolver.ResolveBefore(liveRoot, rev.HookTarget, position, ctx)
            : HookResolver.Resolve(liveRoot, rev.HookTarget, ctx);
          for (int i = 0; i < found.Count; i++)
            if (found[i] is IRenderContainer container) targets.Add(new RevisionTarget(container, rev.Mode));
        }
        else if (rev.StringTarget != null && !stringsReachNothing)
        {
          var wraps = TextOccurrenceFinder.FindAndWrap(liveRoot, rev.StringTarget, position);
          for (int i = 0; i < wraps.Count; i++) targets.Add(new RevisionTarget(wraps[i], rev.Mode));
        }
      }
      StyleTargets(targets, d.Styles, false, liveRoot, ctx);
      RenderInPlace(targets, d.InnerEnchantments, renderHook, liveRoot, ctx);
      FinishTargets(targets, d.Styles, liveRoot, ctx);
    }

    /// <summary>
    /// What's left to do once <see cref="RenderInPlace"/> has filled the
    /// targets: the wraps around matched text come off, and
    /// <paramref name="styles"/> go around the whole page if it was one of them.
    /// </summary>
    internal static void FinishTargets(List<RevisionTarget> targets, List<StyleSpec> styles, RenderRoot root, MacroContext ctx)
    {
      var wraps = new List<object>();
      for (int i = 0; i < targets.Count; i++)
      {
        wraps.Add(targets[i].Target);
        var css = targets[i].Target is RenderRoot ? OnElement(styles) : null;
        if (css == null) continue;
        var layer = StyleNodeFor(new List<StyleSpec> { css }, null);
        EnchantmentPass.MarkWholePage(layer);
        TargetWraps.Place(root, null, root, layer, layer, TargetWraps.ChangeOrder(ctx?.NextWrapOrder() ?? 0));
      }
      HookWraps.TakeOff(root, wraps);
    }

    /// <summary>The one of a changer's layers that goes on the element itself, or null: the others are transitions.</summary>
    private static StyleSpec OnElement(List<StyleSpec> styles)
    {
      for (int i = 0; styles != null && i < styles.Count; i++)
        if (styles[i] != null && styles[i].Transition == null) return styles[i];
      return null;
    }

    /// <summary>Where one rendering of a revision's or a reveal's content goes, and how.</summary>
    internal struct RevisionTarget
    {
      public readonly IRenderContainer Target;
      public readonly RevisionMode Mode;

      /// <summary>The layers around what renders here, or null for none.</summary>
      public readonly List<StyleSpec> Styles;

      public RevisionTarget(IRenderContainer target, RevisionMode mode, List<StyleSpec> styles = null)
      {
        Target = target;
        Mode = mode;
        Styles = styles;
      }
    }

    /// <summary>
    /// Puts <paramref name="styles"/>, a changer's layers, on the elements of
    /// <paramref name="targets"/>, before its content renders into them.
    /// Reference's <c>renderInto</c> sets them on the target itself, so they
    /// style all that's in it, merge with the ones it has, and stay when it's
    /// filled again. Text a revision matched loses its element afterwards, and
    /// them with it. A transition is for the new content alone, unless a
    /// <c>(replace:)</c> leaves nothing else: then it's outside the styles, for
    /// them to come in with it. <paramref name="ownPlace"/> says the targets are
    /// the changer's own hook, which has it inside, as any hook does.
    /// </summary>
    internal static void StyleTargets(List<RevisionTarget> targets, List<StyleSpec> styles, bool ownPlace, RenderRoot root, MacroContext ctx)
    {
      if (targets.Count == 0 || styles == null || styles.Count == 0) return;
      var css = OnElement(styles);
      var transition = styles.Count == 1 && css != null ? null : styles.FindAll(layer => layer?.Transition != null);
      // One more search of the page, for where the targets are.
      ctx?.SpendOnMoreTargetWalks(1);
      var parents = new NodeParents(root);
      for (int i = 0; i < targets.Count; i++)
      {
        var target = (RenderNode)targets[i].Target;
        // The page gets them once it's filled, as FinishTargets does.
        bool hasElement = !(target is RenderRoot) && !EnchantmentPass.IsMatchedText(target);
        bool replaces = targets[i].Mode == RevisionMode.Replace;
        bool outside = transition != null && hasElement && replaces && !ownPlace;
        if (hasElement) TargetWraps.StyleOwn(root, parents, target, css, outside ? transition[0] : null, replaces);
        if (!outside) targets[i] = new RevisionTarget(targets[i].Target, targets[i].Mode, transition);
      }
    }

    /// <summary>
    /// As <see cref="StyleTargets"/>, for a hook that's about to be filled again,
    /// by a <c>(show:)</c>, a <c>(rerun:)</c> or a <c>(live:)</c> of its own. Does
    /// nothing without a <paramref name="root"/>: what another hook did when it
    /// was shown has taken this one off the page.
    /// </summary>
    internal static void StyleFilled(RenderHookNode hook, List<StyleSpec> styles, RenderRoot root, MacroContext ctx)
    {
      if (root == null) return;
      StyleTargets(new List<RevisionTarget> { new RevisionTarget(hook, RevisionMode.Replace) }, styles, false, root, ctx);
    }

    /// <summary>
    /// Renders <paramref name="renderHook"/> into each target, as reference
    /// inserts a revision's content into every target before running any of
    /// it. Each target first gets an empty placeholder: the only child for
    /// <see cref="RevisionMode.Replace"/>, the last for
    /// <see cref="RevisionMode.Append"/>, the first for
    /// <see cref="RevisionMode.Prepend"/>. A target still being written has
    /// what's written so far moved aside first. Then each placeholder gets its
    /// own rendering, with the target's styles inside it, the ones on the
    /// page in page order and then any already off it, and unwraps into its
    /// target if it's still there.
    ///
    /// <para><paramref name="inner"/>, the changer's <c>(enchant-in:)</c>
    /// enchantments, go to each target, so they reach all it holds, as in 3.3.9.</para>
    ///
    /// <para>So a revision in the content lands on top of it, and after an
    /// inner <c>(replace:)</c> the rest of the content goes nowhere. Each
    /// rendering is charged a fixed cost before it starts and its size after
    /// it finishes, and the budget error, once reached, takes the place of
    /// the rest.</para>
    /// </summary>
    internal static void RenderInPlace(List<RevisionTarget> targets, List<Enchantment> inner, System.Action<IRenderOutput> renderHook, RenderRoot liveRoot, MacroContext ctx)
    {
      if (targets.Count == 0) return;
      if (inner != null && inner.Count > 0 && ctx != null)
        for (int i = 0; i < targets.Count; i++) EnchantmentPass.AddInner(inner, targets[i].Target as RenderNode, ctx.NextWrapOrders(inner.Count), ctx);

      // Nested revisions recurse through the loop, so what comes before it,
      // and what it looks up, is kept off this method's stack frame.
      var placeholders = PlantPlaceholders(targets, liveRoot);
      var order = OrderOf(placeholders, liveRoot, ctx);
      var spans = placeholders.Count > 1 && liveRoot != null && ctx != null && ctx.UsesCollapsedWhitespace
        ? new CollapsedTargets(placeholders, liveRoot, ctx) : null;
      for (int k = 0; k < order.Count; k++)
      {
        if (ctx != null && ctx.RenderBlocked) return;
        var placeholder = (RenderHookNode)placeholders[order[k]];
        var builder = RenderTreeBuilder.ForPlaceholder(placeholder, targets[order[k]].Target, liveRoot);
        if (spans != null) builder.SetBaseInCollapse(spans.Hold(placeholder));
        // Revisions nested in revisions recurse through here, so the stack is
        // checked as a custom macro's is, with reference's depth wording.
        if (!CustomMacroRunner.HasStackRoom())
        {
          builder.Error("Printing this expression may have trapped me in an infinite loop.");
          builder.FinishBase();
          return;
        }
        if (ctx != null && !ctx.TrySpendOnSplice(MacroContext.LoopIterationCost))
        {
          builder.Error(MacroContext.OverBudgetMessage);
          builder.FinishBase();
          return;
        }

        bool opened = builder.PushStyles(targets[order[k]].Styles);
        builder.MarkLayers();
        renderHook?.Invoke(builder);
        if (opened) builder.PopStyle();
        // While the passage renders, whitespace collapses at the end, and needs the layers.
        if (ctx != null && ctx.CollapseEachRender) builder.TakeOffLayerHooks();

        bool fits = ctx == null || ctx.TrySpendOnSplice(RenderNodes.SpliceCost(placeholder.Children));
        if (!fits)
        {
          placeholder.Children.Clear();
          placeholder.Children.Add(new RenderErrorNode { Message = MacroContext.OverBudgetMessage });
        }
        builder.FinishBase();
        if (!fits) return;
      }
    }

    private static List<RenderNode> PlantPlaceholders(List<RevisionTarget> targets, RenderRoot liveRoot)
    {
      var placeholders = new List<RenderNode>(targets.Count);
      for (int i = 0; i < targets.Count; i++)
      {
        var target = targets[i].Target;
        if (target is IHideable hideable && hideable.Writer != null) hideable.Writer.MoveAside(hideable);
        // 3.3.9 dates the element a revision renders into, appending or not.
        liveRoot?.TransitionIds?.MarkRendered(target as RenderNode);
        var placeholder = new RenderHookNode { IsLayer = true };
        switch (targets[i].Mode)
        {
          case RevisionMode.Replace:
            target.Children.Clear();
            target.Children.Add(placeholder);
            break;
          case RevisionMode.Append:
            target.Children.Add(placeholder);
            break;
          case RevisionMode.Prepend:
            target.Children.Insert(0, placeholder);
            break;
        }
        placeholders.Add(placeholder);
      }
      return placeholders;
    }

    private static List<int> OrderOf(List<RenderNode> placeholders, RenderRoot liveRoot, MacroContext ctx)
    {
      // Finding the page order is one more search of the page, charged like
      // the others. Past the budget the targets keep their own order.
      if (placeholders.Count > 1 && (ctx == null || ctx.TrySpendOnTargetWalk(liveRoot)))
        return RenderNodes.PageOrder(liveRoot, placeholders);
      var order = new List<int>(placeholders.Count);
      for (int i = 0; i < placeholders.Count; i++) order.Add(i);
      return order;
    }

    /// <summary>Which placeholders are in a <c>{…}</c> span, found in one search rather than one each, and again only once the content has moved lines about.</summary>
    private sealed class CollapsedTargets
    {
      private readonly List<RenderNode> _placeholders;
      private readonly RenderRoot _root;
      private readonly MacroContext _context;
      private HashSet<RenderNode> _inside;
      private int _linesMoved;

      public CollapsedTargets(List<RenderNode> placeholders, RenderRoot root, MacroContext context)
      {
        _placeholders = placeholders;
        _root = root;
        _context = context;
      }

      public bool Hold(RenderNode placeholder)
      {
        if (_inside == null || _linesMoved != _context.LinesMoved) _inside = RenderNodes.InsideCollapse(_root, _placeholders);
        _linesMoved = _context.LinesMoved;
        return _inside.Contains(placeholder);
      }
    }

    /// <summary>
    /// Execute an interaction changer. Records a persistent
    /// <see cref="Interaction"/> on <see cref="MacroContext.Interactions"/>
    /// (target query, composed style layers, deferred-hook renderer, mode,
    /// kind, and a stable region id) rather than resolving and wrapping inline.
    /// <see cref="InteractionPass"/> re-resolves and re-wraps it after the body
    /// render and after every dispatch, so a target declared later in the
    /// passage — or created by a click-deferred hook — is still caught. (Eager
    /// apply-time resolution used to miss those.)
    ///
    /// <para>
    /// The hook it's attached to, <paramref name="own"/>, stands empty where
    /// it's written, as reference's disabled <c>&lt;tw-hook&gt;</c> does. For a
    /// plain (non-combo) interaction it's tagged with the region id as the
    /// reveal anchor, which the dispatch finds in the live tree by that tag and
    /// fills with the deferred hook's render. The composed style layers go on
    /// it then, not on the armed region (reference applies the descriptor's
    /// styles at the event's <c>renderInto</c>); the armed region is styled by
    /// the macro's optional second argument.
    /// </para>
    ///
    /// <para>
    /// A <c>(link:)</c>-family interaction (<see cref="InteractionSpec.LinkText"/>
    /// set) is <em>self-armed</em>: instead of targeting existing content it
    /// plants its own label, armed each pass by tag, in the reveal anchor. A
    /// (replace:) of the hook or a (rerun:) takes the link out with the rest.
    /// </para>
    /// </summary>
    private static void RunInteraction(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, OwnHook own)
    {
      if (ctx == null) { output.Error("interaction changers require a render context"); return; }

      var spec = d.Interaction;
      if (spec == null || (spec.HookTarget == null && spec.StringTarget == null && spec.LinkText == null)) return;

      // Snapshot the composed style layers; the dispatch clones them again
      // when rendering, so these stay an immutable template across passes.
      var styles = new List<StyleSpec>(d.Styles.Count);
      for (int i = 0; i < d.Styles.Count; i++) styles.Add(d.Styles[i]?.Clone());

      var missing = spec.ThenGoto != null ? ctx.MissingPassageError("link to", spec.ThenGoto) : null;
      if (missing != null)
      {
        own?.Open(output as RenderTreeBuilder);
        BodyRenderer.PrintLabel(spec.LinkText, output, ctx, spec.LinkIsVerbatim);
        output.Error(missing.ErrorMessage);
        own?.Close(output as RenderTreeBuilder);
        return;
      }

      bool showsNothing = !d.Enabled && spec.LinkText != null;
      string regionId = ctx.AllocateRegionId();
      if (output is RenderTreeBuilder builder)
      {
        if (own == null && spec.Mode == null) own = new OwnHook(null, Ast.Body.HookAnchor.None, null, null);
        if (own != null)
        {
          var hook = own.Open(builder);
          if (spec.Mode == null) hook.RevealRegionId = regionId;
          if (spec.LinkText != null) BodyRenderer.PlantLink(builder, regionId, spec.LinkText, ctx, spec.LinkIsVerbatim);
          own.Close(builder);
        }
      }

      ctx.Interactions.Add(new Interaction
      {
        Order = ctx.NextWrapOrder(),
        Target = spec.HookTarget,
        StringTarget = spec.StringTarget,
        LabelTarget = spec.LinkText != null,
        Kind = spec.Kind,
        Mode = spec.Mode,
        Once = spec.Once,
        RevealMode = spec.RevealMode ?? (spec.Once ? RevisionMode.Append : RevisionMode.Replace),
        ArmChanger = spec.ArmChanger,
        ArmLambda = spec.ArmLambda,
        Styles = styles,
        InnerEnchantments = d.InnerEnchantments,
        Loop = d.Iteration,
        ThenGoto = spec.ThenGoto,
        Move = spec.ThenGoto != null ? d.PassageMove : null,
        KeepsLabel = spec.LinkText != null && !spec.Once && spec.RevealMode == RevisionMode.Replace,
        RenderDeferredHook = showsNothing ? _ => { } : renderHook,
        HiddenOnceUsed = showsNothing ? own?.HiddenOnceUsed : null,
        TempScopes = ctx.Store.CaptureScopeChain(),
        RegionId = regionId
      });
    }

    /// <summary>
    /// One node holding copies of all of <paramref name="styles"/>, tagged with
    /// <paramref name="source"/>. Copied so the enchantment can be re-applied to
    /// many targets across passes without nodes sharing a StyleSpec. A
    /// transition goes first, for the styles to come in with it: reference
    /// puts one on the whole element when it isn't rendering anything.
    /// </summary>
    internal static RenderStyleNode StyleNodeFor(List<StyleSpec> styles, Enchantment source)
    {
      var node = new RenderStyleNode { SourceEnchantment = source };
      for (int i = 0; i < styles.Count; i++)
        if (styles[i]?.Transition != null) node.Styles.Insert(0, styles[i].Clone());
        else node.Styles.Add(styles[i]?.Clone());
      return node;
    }

    /// <summary>
    /// This changer as one application of it runs, which is when reference
    /// runs it. Each (for:) runs its lambda over its values in turn
    /// (<see cref="FilterLoop"/>), and an error there ends the run, as
    /// reference's <c>Changer.run</c> returns it, so the changers after that
    /// (for:) are left out and the hook renders once with those before it.
    /// <c>run</c> drops the result of every changer after the first, so
    /// <paramref name="error"/> is set only when the (for:) comes first, as in
    /// 3.3.9 and 4.0: <c>(text-style: "bold")+(for: _x where "x", 1)[a]</c>
    /// shows a bold a and no error. The renderer reads what it needs, such as
    /// <see cref="Live"/> or <see cref="IsVerbatim"/>, from the result, and a
    /// result runs as it is, so a stored (live:) hook keeps the values its
    /// (for:) picked, as reference re-uses its descriptor. Without a context,
    /// this changer.
    /// </summary>
    internal Changer ForRun(MacroContext ctx, out string error)
    {
      error = null;
      if (ctx == null) return this;
      List<IChangerPatch> ran = null;
      for (int i = 0; i < _patches.Count; i++)
      {
        if (!(_patches[i] is IterationPatch loop) || loop.Iteration == null || loop.Iteration.Picked) continue;
        if (ran == null) ran = new List<IChangerPatch>(_patches);
        var picked = FilterLoop(loop.Iteration, ctx, out string failure);
        if (failure != null)
        {
          ran.RemoveRange(i, ran.Count - i);
          if (i == 0) error = failure;
          break;
        }
        ran[i] = new IterationPatch { Iteration = picked };
      }
      return ran == null ? this : new Changer(ran) { Source = Source, Calls = Calls, _transitionDeferred = _transitionDeferred };
    }

    /// <summary>Run every patch against a fresh descriptor — the single place the patch list is folded, shared by <see cref="Apply"/> and <see cref="GetStyleLayers"/>.</summary>
    private HookDescriptor BuildDescriptor(bool passageLink = false)
    {
      var descriptor = new HookDescriptor();
      for (int i = 0; i < _patches.Count; i++) _patches[i].Apply(descriptor);
      MergeStyles(descriptor.Styles);
      // Reference wraps the hook's contents in its transition container, inside
      // every other style, and only when a transition is named: a time or delay
      // on its own changes nothing. A passage link's layer also holds its passage
      // transition, whose time counts on its own. Reference reads that from the
      // link's own changer and what's enchanted on it or in its label, so no
      // other layer has it.
      var t = descriptor.Transition?.Clone();
      if (t == null) return descriptor;
      t.PassageLink = passageLink;
      if (!passageLink) t.TransitionDepart = t.TransitionArrive = null;
      if (_transitionDeferred && (descriptor.Interaction == null || descriptor.Interaction.LinkText != null)) t.Transition = null;
      // A delay and a skip are the hook transition's alone.
      if (t.Transition == null) t.TransitionDelay = t.TransitionSkip = null;
      if (t.Transition != null || t.TransitionDepart != null || t.TransitionArrive != null || (passageLink && t.TransitionTime != null))
        descriptor.Styles.Add(t);
      return descriptor;
    }

    /// <summary>Puts one layer in place of several, as reference styles one element with all of a composition's changers. See <see cref="StyleMerge"/>.</summary>
    private static void MergeStyles(List<StyleSpec> styles)
    {
      if (styles.Count < 2) return;
      var merge = new StyleMerge();
      for (int i = 0; i < styles.Count; i++) merge.Add(styles[i]);
      styles.Clear();
      styles.Add(merge.Result());
    }

    /// <summary>The passage transitions it gives a command that changes passage, which reads nothing else of it, an <c>(if: false)</c> included.</summary>
    internal PassageMove PassageMove()
    {
      var descriptor = new HookDescriptor();
      for (int i = 0; i < _patches.Count; i++)
        if (_patches[i] is TransitionPatch) _patches[i].Apply(descriptor);
      return descriptor.PassageMove;
    }

    /// <summary>True when the composition has a <c>(transition:)</c>, which reference refuses on a passage link.</summary>
    internal bool HasHookTransition
    {
      get
      {
        var descriptor = BuildDescriptor();
        return descriptor.Transition != null && descriptor.Transition.Transition != null;
      }
    }

    /// <summary>
    /// The style layers alone, which <see cref="EnchantmentPass"/> wraps a target
    /// in and <see cref="InteractionPass"/> an armed region.
    /// <paramref name="passageLink"/> says the layers set a passage link's
    /// transition (<see cref="TargetWraps.InPassageLink"/>). A false condition
    /// changes nothing: it stops a hook from rendering, and these style what's
    /// there already, so <c>(change: ?x, (if: false) + (colour: red))</c> is red.
    /// </summary>
    internal List<StyleSpec> GetStyleLayers(bool passageLink = false) => BuildDescriptor(passageLink).Styles;

    /// <summary>
    /// Structural equality: two changers are equal iff their patch lists are
    /// equal pair-wise (each <see cref="IChangerPatch"/> implements its own
    /// structural equality). Lets <see cref="HarloweValue.Equals"/> recurse
    /// into Changer values without special-casing.
    /// </summary>
    public override bool Equals(object obj)
    {
      if (!(obj is Changer other)) return false;
      if (_patches.Count != other._patches.Count) return false;
      for (int i = 0; i < _patches.Count; i++)
      {
        if (!Equals(_patches[i], other._patches[i])) return false;
      }
      return true;
    }

    public override int GetHashCode()
    {
      int h = _patches.Count;
      for (int i = 0; i < _patches.Count; i++)
        h = (h * 397) ^ (_patches[i]?.GetHashCode() ?? 0);
      return h;
    }
  }
}

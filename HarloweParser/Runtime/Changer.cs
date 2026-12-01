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

    /// <summary>
    /// Construct a changer that wraps a hook in a per-item iteration. The
    /// renderer reads the descriptor's <see cref="IterationSpec"/> and runs
    /// the hook contents once per item, with the lambda's parameter (and
    /// the <c>it</c> slot) bound to that item. Used by <c>(for:)</c>.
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

    /// <summary>False when a condition in this changer, or <c>(hidden:)</c>, hides whatever it's attached to.</summary>
    internal bool IsEnabled => BuildDescriptor().Enabled;

    /// <summary>True when this changer makes content appear on a click or hover.</summary>
    internal bool HasInteraction => BuildDescriptor().Interaction != null;

    /// <summary>True when this changer renders its hook into other hooks: a <c>(replace:)</c>, <c>(append:)</c> or <c>(prepend:)</c>.</summary>
    internal bool HasRevision => BuildDescriptor().Revisions.Count > 0;

    /// <summary>True for the <c>(link:)</c> family, whose label takes the attached hook's place.</summary>
    internal bool HasLinkInteraction => BuildDescriptor().Interaction?.LinkText != null;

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
    /// This changer without its transitions, for the link <c>(link-show:)</c>
    /// draws, which reference styles with <c>transitionDeferred</c> so the
    /// transition plays on what the link reveals.
    /// </summary>
    internal Changer WithoutTransitions()
    {
      var kept = new List<IChangerPatch>(_patches.Count);
      for (int i = 0; i < _patches.Count; i++)
        if (!(_patches[i] is TransitionPatch)) kept.Add(_patches[i]);
      return new Changer(kept);
    }

    /// <summary>
    /// Compose this changer with <paramref name="other"/>, producing a new
    /// changer whose patch list is <c>this</c>'s followed by
    /// <paramref name="other"/>'s. Reading order: <c>A + B</c> means A's
    /// patches run before B's against the shared descriptor — so A's styles
    /// land first (outermost). Matches left-to-right authoring order in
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
    /// <item><b>Iteration</b> (<see cref="IterationSpec"/>): loop, binding
    /// parameter + <c>it</c> per item and emitting the style wrappers around
    /// each iteration's hook render.</item>
    /// <item><b>Styles</b>: emitted once around a single
    /// <paramref name="renderHook"/> call.</item>
    /// </list>
    ///
    /// <para>
    /// <paramref name="ctx"/> is only required when iteration is in play —
    /// pure style and revision changers can pass null. The lambda binding
    /// routes through <see cref="IVariableStore.PushBinding"/> /
    /// <see cref="IVariableStore.PushItBinding"/>, so per-iteration scope is
    /// correctly restored even on early hook exit.
    /// </para>
    ///
    /// <para>Returns whether the descriptor was <em>enabled</em>: false when a
    /// composed conditional (<see cref="ConditionalPatch"/>) suppressed the hook,
    /// in which case nothing renders and nothing registers. The renderer feeds
    /// this into the <c>(else:)</c> pairing (reference's <c>lastHookShown</c>).</para>
    ///
    /// <para><paramref name="aroundLink"/> says the hook is a passage link, where
    /// a <c>(transition-time:)</c> on its own still reaches the host.</para>
    /// </summary>
    public bool Apply(IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx = null, bool aroundLink = false)
    {
      var descriptor = BuildDescriptor(aroundLink);

      // A conditional in the composition disabled the hook: render nothing,
      // register nothing — (if: false) + (click: ?a) must not arm a click.
      if (!descriptor.Enabled) return false;
      return Execute(descriptor, output, renderHook, ctx);
    }

    /// <summary>
    /// A <c>(live:)</c> or <c>(after:)</c> hook's render when its time comes:
    /// the rest of the changer applies, and the hook shows even if a condition
    /// in it was false, as reference's <c>runLiveHook</c> forces its descriptor
    /// enabled.
    /// </summary>
    internal void ApplyLive(IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
      => Execute(BuildDescriptor(), output, renderHook, ctx);

    /// <summary>What the changer's <c>(live:)</c> or <c>(after:)</c> asks for, or null when it has neither.</summary>
    internal LiveSpec Live => BuildDescriptor().Live;

    private static bool Execute(HookDescriptor descriptor, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
    {

      // An interaction defers the hook, which a revision or a (for:) can't
      // follow, so composing one with either is an in-prose error rather than
      // half of it. A (for:) with a revision runs the revision once per pass,
      // as reference's renderInto loops over its loop variables. (Styles
      // compose with anything.)
      int exclusiveCount = (descriptor.Interaction != null ? 1 : 0)
                         + (descriptor.Revisions.Count > 0 || descriptor.Iteration != null ? 1 : 0);
      if (exclusiveCount > 1)
      {
        output.Error("changers can't be combined here: (click:)/revision/(for:) each consume the hook differently");
        return true;
      }

      if (descriptor.Interaction != null)
      {
        RunInteraction(descriptor, output, renderHook, ctx);
      }
      else if (descriptor.Iteration != null)
      {
        if (ctx == null)
        {
          output.Error("(for:) requires a render context with a variable store");
          return true;
        }
        RunIteration(descriptor, output, renderHook, ctx);
      }
      else if (descriptor.Revisions.Count > 0)
      {
        RunRevision(descriptor, output, renderHook, ctx);
      }
      else
      {
        RunStyles(descriptor.Styles, output, renderHook);
      }
      return true;
    }

    private static void RunIteration(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
    {
      var iter = d.Iteration;
      if (iter.Items == null) return;
      for (int i = 0; i < iter.Items.Count; i++)
      {
        // A custom macro's (output-data:) or a (goto:) in the loop ends it.
        if (ctx.RenderBlocked) return;
        // Loops multiply when nested, so each pass counts toward the render's budget.
        if (!ctx.TrySpendOnSplice(MacroContext.LoopIterationCost))
        {
          output.Error(MacroContext.OverBudgetMessage);
          return;
        }
        var item = iter.Items[i];
        if (item != null && item.IsError) { output.Error(item.ErrorMessage); continue; }
        // The iteration's own scope holds the loop variable, so a click armed
        // inside the loop still finds this iteration's value when it fires.
        using (ctx.Store.PushTempScope())
        using (ctx.Store.PushItBinding(item))
        using (ctx.Store.PushPosBinding(i + 1))
        {
          // A temp loop variable just lives in that scope. A binding would take
          // it back out when the iteration ends, before any click could read it.
          System.IDisposable storyBinding = null;
          if (iter.ParamIsTemporary) ctx.Store.SetInCurrentScope(iter.ParamName, true, item);
          else storyBinding = ctx.Store.PushBinding(iter.ParamName, false, item);
          using (storyBinding)
          {
            if (d.Revisions.Count > 0) RunRevision(d, output, renderHook, ctx);
            else RunStyles(d.Styles, output, renderHook);
          }
        }
      }
    }

    private static void RunStyles(List<StyleSpec> styles, IRenderOutput output, System.Action<IRenderOutput> renderHook)
    {
      if (output is RenderTreeBuilder builder)
      {
        bool opened = builder.PushStyles(styles);
        renderHook?.Invoke(output);
        if (opened) builder.PopStyle();
        return;
      }
      for (int i = 0; i < styles.Count; i++) output.PushStyle(styles[i]);
      renderHook?.Invoke(output);
      for (int i = styles.Count - 1; i >= 0; i--) output.PopStyle();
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
            ? HookResolver.ResolveBefore(liveRoot, rev.HookTarget, position)
            : HookResolver.Resolve(liveRoot, rev.HookTarget);
          for (int i = 0; i < found.Count; i++)
            if (found[i] is IRenderContainer container) targets.Add(new RevisionTarget(container, rev.Mode));
        }
        else if (rev.StringTarget != null && !stringsReachNothing)
        {
          var wraps = TextOccurrenceFinder.FindAndWrap(liveRoot, rev.StringTarget, position);
          for (int i = 0; i < wraps.Count; i++) targets.Add(new RevisionTarget(wraps[i], rev.Mode));
        }
      }
      RenderInPlace(targets, d.Styles, renderHook, liveRoot, ctx);
    }

    /// <summary>Where one rendering of a revision's or a reveal's content goes, and how.</summary>
    internal struct RevisionTarget
    {
      public readonly IRenderContainer Target;
      public readonly RevisionMode Mode;

      public RevisionTarget(IRenderContainer target, RevisionMode mode)
      {
        Target = target;
        Mode = mode;
      }
    }

    /// <summary>
    /// Renders <paramref name="renderHook"/> into each target, as reference
    /// inserts a revision's content into every target before running any of
    /// it. Each target first gets an empty placeholder: the only child for
    /// <see cref="RevisionMode.Replace"/>, the last for
    /// <see cref="RevisionMode.Append"/>, the first for
    /// <see cref="RevisionMode.Prepend"/>. A target still being written has
    /// what's written so far moved aside first. Then each placeholder gets its
    /// own rendering, with <paramref name="styles"/> inside it, the ones on the
    /// page in page order and then any already off it, and unwraps into its
    /// target if it's still there.
    ///
    /// <para>So a revision in the content lands on top of it, and after an
    /// inner <c>(replace:)</c> the rest of the content goes nowhere. Each
    /// rendering is charged a fixed cost before it starts and its size after
    /// it finishes, and the budget error, once reached, takes the place of
    /// the rest.</para>
    /// </summary>
    internal static void RenderInPlace(List<RevisionTarget> targets, List<StyleSpec> styles, System.Action<IRenderOutput> renderHook, RenderRoot liveRoot, MacroContext ctx)
    {
      if (targets.Count == 0) return;

      var placeholders = new List<RenderNode>(targets.Count);
      for (int i = 0; i < targets.Count; i++)
      {
        var target = targets[i].Target;
        if (target is IHideable hideable && hideable.Writer != null) hideable.Writer.MoveAside(hideable);
        var placeholder = new RenderHookNode();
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

      // Finding the page order is one more search of the page, charged like
      // the others. Past the budget the targets keep their own order.
      List<int> order;
      if (placeholders.Count > 1 && (ctx == null || ctx.TrySpendOnTargetWalk(liveRoot)))
        order = RenderNodes.PageOrder(liveRoot, placeholders);
      else
      {
        order = new List<int>(placeholders.Count);
        for (int i = 0; i < placeholders.Count; i++) order.Add(i);
      }
      for (int k = 0; k < order.Count; k++)
      {
        if (ctx != null && ctx.RenderBlocked) return;
        var placeholder = (RenderHookNode)placeholders[order[k]];
        var builder = RenderTreeBuilder.ForPlaceholder(placeholder, targets[order[k]].Target, liveRoot);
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

        bool opened = builder.PushStyles(styles);
        builder.MarkLayers();
        renderHook?.Invoke(builder);
        if (opened) builder.PopStyle();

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
    /// For a plain (non-combo) interaction, also plants an empty anonymous
    /// hook at the current output position, tagged with the region id — the
    /// reveal anchor the dispatch fills with the deferred hook's render,
    /// mirroring reference's hidden attached-hook element. The dispatch finds
    /// it in the live tree by tag. The composed
    /// style layers wrap that deferred render, not the armed region
    /// (reference applies the descriptor's styles at the event's
    /// <c>renderInto</c>); the armed region is styled by the macro's optional
    /// second argument.
    /// </para>
    ///
    /// <para>
    /// A <c>(link:)</c>-family interaction (<see cref="InteractionSpec.LinkText"/>
    /// set) is <em>self-armed</em>: instead of targeting existing content it
    /// plants its own label (armed each pass by tag) plus the reveal anchor —
    /// wrapping the label for the <c>-replace</c> variants so the fill removes
    /// the link, a sibling otherwise so the link stays.
    /// </para>
    /// </summary>
    private static void RunInteraction(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx)
    {
      if (ctx == null) { output.Error("interaction changers require a render context"); return; }

      var spec = d.Interaction;
      if (spec == null || (spec.HookTarget == null && spec.StringTarget == null && spec.LinkText == null)) return;

      // Snapshot the composed style layers; the dispatch clones them again
      // when rendering, so these stay an immutable template across passes.
      var styles = new List<StyleSpec>(d.Styles.Count);
      for (int i = 0; i < d.Styles.Count; i++) styles.Add(d.Styles[i]?.Clone());

      string regionId = ctx.AllocateRegionId();
      if (output is Rendering.RenderTreeBuilder builder)
      {
        if (spec.LinkText != null)
        {
          // (link:)-family: the macro's own footprint replaces the hook — a
          // tagged label the pass arms, plus the reveal anchor the dispatch
          // fills (wrapping the label for the -replace variants, a sibling
          // otherwise, so replace's fill removes the link and the rest keep it).
          builder.PlantLinkLabel(regionId, spec.LinkText, spec.LinkReplacesLabel);
          if (!spec.LinkReplacesLabel) builder.PlantAnchor(regionId);
        }
        else if (spec.Mode == null)
        {
          builder.PlantAnchor(regionId);
        }
      }

      ctx.Interactions.Add(new Interaction
      {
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
        RenderDeferredHook = renderHook,
        TempScopes = ctx.Store.CaptureScopeChain(),
        RegionId = regionId
      });
    }

    /// <summary>
    /// Apply this changer's effect to an <em>already-rendered</em> container in
    /// place — the mechanism behind <c>(change:)</c> and <c>(enchant:)</c>,
    /// which target existing render-tree nodes rather than an attached hook.
    /// The target's children are wrapped in one <see cref="RenderStyleNode"/>
    /// holding the changer's layers (outermost = first composed layer), as
    /// <see cref="Apply"/> produces for a hook.
    ///
    /// <para>
    /// Only the changer's style layers are meaningful here: iteration and
    /// revision patches describe how to <em>produce</em> content, not how to
    /// restyle existing content, so they are ignored. A changer with no style
    /// layers is a no-op.
    /// </para>
    ///
    /// <para>
    /// <paramref name="source"/> tags every created <see cref="RenderStyleNode"/>
    /// with the enchantment that produced it, so a future
    /// <see cref="EnchantmentPass.Update"/> can unwrap the prior pass before
    /// re-applying — necessary now that dispatch re-renders run the enchant
    /// pass more than once. Pass <c>null</c> (the default) for one-shot
    /// <c>(change:)</c> applications, whose wraps survive re-passes intact.
    /// </para>
    /// </summary>
    public void ApplyTo(IRenderContainer target, Enchantment source = null)
    {
      if (target == null) return;
      var styles = BuildStyles();
      if (styles.Count == 0) return;

      var styleNode = StyleNodeFor(styles, source);
      styleNode.Children.AddRange(target.Children);
      target.Children.Clear();
      target.Children.Add(styleNode);
    }

    /// <summary>
    /// One node holding copies of all of <paramref name="styles"/>, tagged with
    /// <paramref name="source"/>. Copied so the enchantment can be re-applied to
    /// many targets across passes without nodes sharing a StyleSpec.
    /// </summary>
    internal static RenderStyleNode StyleNodeFor(List<StyleSpec> styles, Enchantment source)
    {
      var node = new RenderStyleNode { SourceEnchantment = source };
      for (int i = 0; i < styles.Count; i++) node.Styles.Add(styles[i]?.Clone());
      return node;
    }

    /// <summary>
    /// Apply this changer's style layers to a resolved target, dispatching on its
    /// shape: a hook has its children wrapped via
    /// <see cref="ApplyTo(IRenderContainer, Enchantment)"/>; a
    /// <see cref="RenderLinkNode"/> matched by <c>?link</c> — a container too,
    /// but one whose element the host renders — is wrapped <em>node-and-all</em>
    /// in place within <paramref name="root"/> via <see cref="ApplyToNode(IRenderContainer, RenderNode, Enchantment)"/>,
    /// keeping the style layer around the link the way reference wraps
    /// <c>&lt;tw-enchantment&gt;</c> around <c>&lt;tw-link&gt;</c> (and the flat
    /// <see cref="IRenderOutput.Link"/> event intact inside it). Lets
    /// <c>(enchant:)</c>/<c>(change:)</c> style links — reference Harlowe's
    /// <c>?Link</c> built-in target.
    /// </summary>
    public void ApplyToTarget(IRenderContainer root, RenderNode target, Enchantment source = null)
    {
      if (target is RenderLinkNode) ApplyToNode(root, target, source);
      else if (target is IRenderContainer container) ApplyTo(container, source);
      else ApplyToNode(root, target, source);
    }

    /// <summary>
    /// Wrap <paramref name="target"/> node-and-all in this changer's style layers,
    /// replacing it in place within <paramref name="root"/> — the wrap goes around
    /// the node itself rather than its children (how <c>?link</c> matches are
    /// styled). The style nodes carry <paramref name="source"/> so
    /// <see cref="EnchantmentPass.Disenchant"/> unwraps them by tag, exactly as on
    /// the container path.
    /// </summary>
    public void ApplyToNode(IRenderContainer root, RenderNode target, Enchantment source = null)
    {
      if (root == null || target == null) return;
      var wrapped = WrapInStyles(target, source);
      if (!ReferenceEquals(wrapped, target)) RenderNodes.ReplaceChild(root, target, wrapped);
    }

    /// <summary>As <see cref="ApplyToNode(IRenderContainer, RenderNode, Enchantment)"/>, for a pass wrapping many links, whose positions were recorded once.</summary>
    internal void ApplyToNode(NodePositions positions, RenderNode target, Enchantment source)
    {
      var wrapped = WrapInStyles(target, source);
      if (!ReferenceEquals(wrapped, target)) positions.Replace(target, wrapped);
    }

    /// <summary>Builds this changer's style layers around <paramref name="target"/> and returns the outermost, or <paramref name="target"/> itself when there are none. Doesn't place the result in the tree.</summary>
    private RenderNode WrapInStyles(RenderNode target, Enchantment source)
    {
      var styles = BuildStyles(aroundLink: target is RenderLinkNode);
      if (styles.Count == 0) return target;
      var styleNode = StyleNodeFor(styles, source);
      styleNode.Children.Add(target);
      return styleNode;
    }

    /// <summary>Run every patch against a fresh descriptor — the single place the patch list is folded, shared by <see cref="Apply"/> and <see cref="BuildStyles"/>.</summary>
    private HookDescriptor BuildDescriptor(bool aroundLink = false)
    {
      var descriptor = new HookDescriptor();
      for (int i = 0; i < _patches.Count; i++) _patches[i].Apply(descriptor);
      // Reference wraps the hook's contents in its transition container, inside
      // every other style, and only when a transition is named: a time or delay
      // on its own changes nothing. Around a passage link a time on its own
      // still counts, because (transition-time:) also sets how long the passage
      // transition takes.
      var t = descriptor.Transition;
      if (t != null && (t.Transition != null || t.TransitionDepart != null || t.TransitionArrive != null
          || (aroundLink && t.TransitionTime != null)))
        descriptor.Styles.Add(t);
      return descriptor;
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

    /// <summary>Build the descriptor and return its style layers — the shared front of <see cref="ApplyTo"/> / <see cref="ApplyToNode(IRenderContainer, RenderNode, Enchantment)"/>, also read by <see cref="InteractionPass"/> for armed-region styling. Empty when a composed conditional disabled the descriptor, so <c>(change: ?x, (if: false) + (colour: red))</c> applies nothing.</summary>
    internal List<StyleSpec> GetStyleLayers() => BuildStyles();

    private List<StyleSpec> BuildStyles(bool aroundLink = false)
    {
      var descriptor = BuildDescriptor(aroundLink);
      if (!descriptor.Enabled) descriptor.Styles.Clear();
      return descriptor.Styles;
    }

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

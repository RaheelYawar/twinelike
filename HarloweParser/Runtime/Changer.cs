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

    /// <summary>True when an <c>(after-error:)</c> is part of this changer.</summary>
    internal bool AwaitsError => BuildDescriptor().AwaitsError;

    /// <summary>What the <c>(append-with:)</c> family in this changer adds to a hook's contents.</summary>
    internal List<ContentPatch> Content => BuildDescriptor().Content;

    /// <summary>True when a <c>(collapse:)</c> is part of this changer.</summary>
    internal bool Collapses => BuildDescriptor().Collapses;

    /// <summary>The name a <c>(hook:)</c> in this changer gives its hook, whether or not the changer shows it, or null.</summary>
    internal string HookName => BuildDescriptor().HookName;

    /// <summary>
    /// What its <c>(hook:)</c> names the hook it's attached to as that's
    /// written, or null. What the content renders into takes the name, so a hook
    /// beside a revision isn't named, unless it renders nothing now, as a hidden
    /// one does. One holding a link is named once that's used.
    /// </summary>
    internal string NameFor(bool isHidden)
    {
      var descriptor = BuildDescriptor();
      bool rendersNow = !isHidden && descriptor.Enabled && !descriptor.AwaitsEvent;
      return descriptor.HasLink || rendersNow && descriptor.Revisions.Count > 0 ? null : descriptor.HookName;
    }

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
    /// Whether this changer may be given to <c>(change:)</c>, <c>(enchant:)</c>
    /// and the like: reference's <c>canEnchant</c>, which is false for a
    /// <c>(replace:)</c> or its kin and for <c>(link-reveal-goto:)</c>, alone or
    /// in a composition. Other links and clicks are let through and do nothing
    /// there, as in 3.3.9 (measured), though its article says otherwise. The
    /// <c>(append-with:)</c> family is refused too.
    /// </summary>
    public bool CanEnchant
    {
      get
      {
        for (int i = 0; i < _patches.Count; i++)
          if (_patches[i] is RevisionPatch || _patches[i] is ContentPatch || _patches[i] is InteractionPatch click && click.Interaction.ThenGoto != null) return false;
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
    internal bool HasInteraction => BuildDescriptor().Interactions.Count > 0;

    /// <summary>True when something in it holds its hook back until a click or hover on something else.</summary>
    internal bool AwaitsEvent => BuildDescriptor().AwaitsEvent;

    /// <summary>True when this changer renders its hook into other hooks: a <c>(replace:)</c>, a <c>(click-append:)</c>.</summary>
    internal bool HasRevision => BuildDescriptor().Revisions.Count > 0;

    /// <summary>True for the <c>(link:)</c> family, whose label takes the attached hook's place.</summary>
    internal bool HasLinkInteraction => BuildDescriptor().HasLink;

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
        return descriptor.Interactions.Count > 0 || descriptor.Revisions.Count > 0 || descriptor.Loops.Count > 0 || descriptor.Transition?.Transition != null;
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
      renderHook = TakeBrokenLinks(descriptor, ctx) ?? renderHook;

      // A conditional in the composition disabled the hook: render nothing. In
      // 3.3.9 that doesn't stop a link or a (click:) after it from waiting: a
      // used (link:) then shows nothing, and a (click:) shows the hook anyway.
      if (!descriptor.Enabled && descriptor.Interactions.Count == 0) return false;
      // Only a command that shows a link of its own heeds it.
      if (aroundCommand && (aroundLink || _transitionDeferred) && descriptor.Action != null) descriptor.Styles.Add(new StyleSpec { LinkAction = descriptor.Action });
      // Every target of a revision renders in one temp scope, as reference runs them at once.
      using (descriptor.Revisions.Count > 0 && descriptor.Interactions.Count == 0 && descriptor.Loops.Count == 0 ? ctx?.Store?.PushTempScope() : null)
        return Execute(descriptor, output, renderHook, ctx, aroundCommand, own);
    }

    /// <summary>
    /// This changer for a custom command that holds <paramref name="temps"/>.
    /// Reference gives a command its variables as loops of one value each, and
    /// loops run as often as the shortest, so a <c>(for:)</c> attached to one
    /// runs it once, unless it loops over the only variable there is.
    /// </summary>
    internal Changer LoopingOverTemps(Dictionary<string, HarloweValue> temps)
    {
      var loops = BuildDescriptor().Loops;
      if (loops.Count == 0) return this;
      foreach (var temp in temps)
      {
        if (loops.Exists(loop => loop.ParamIsTemporary && loop.ParamName == temp.Key)) continue;
        var patches = new List<IChangerPatch>(_patches);
        patches.Add(new IterationPatch
        {
          Iteration = new IterationSpec { Items = new List<HarloweValue> { temp.Value }, ParamName = temp.Key, ParamIsTemporary = true, Picked = true }
        });
        return new Changer(patches) { Source = Source, Calls = Calls };
      }
      return this;
    }

    /// <summary>
    /// A <c>(live:)</c>, <c>(after:)</c> or <c>(after-error:)</c> hook's render when its time comes:
    /// the rest of the changer applies, and the hook shows even if a condition
    /// in it was false, as reference's <c>runLiveHook</c> forces its descriptor
    /// enabled. <paramref name="output"/> writes into <paramref name="hook"/>,
    /// which is on <paramref name="root"/> and takes the styles itself.
    /// </summary>
    internal void ApplyLive(RenderHookNode hook, RenderRoot root, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, bool passesReplace)
    {
      var descriptor = ForRun(ctx, out string error).BuildDescriptor();
      if (error != null) output.Error(error);
      renderHook = TakeBrokenLinks(descriptor, ctx) ?? renderHook;
      if (descriptor.Interactions.Count == 0 && descriptor.Revisions.Count == 0)
      {
        StyleFilled(hook, descriptor.Styles, root, ctx);
        descriptor.Styles.Clear();
      }
      descriptor.PassesReplace = passesReplace;
      Execute(descriptor, output, renderHook, ctx, false, new OwnHook(hook));
    }

    /// <summary>The enchantments it gives the hook it's attached to, from the <c>(enchant-in:)</c> family.</summary>
    internal List<Enchantment> InnerEnchantments => BuildDescriptor().InnerEnchantments;

    /// <summary>Whether a <c>(for:)</c> loop of its has no values, which leaves the hook empty rather than hidden.</summary>
    internal bool LoopsOverNothing => RunNoPasses(BuildDescriptor().Loops);

    /// <summary>True for loops that end before they begin, as one of them has nothing to loop over. False with no loops.</summary>
    internal static bool RunNoPasses(List<IterationSpec> loops)
      => loops.Exists(loop => loop.Items == null || loop.Items.Count == 0);

    /// <summary>Whether its hook's contents run in a temp scope that's open when they do: that of a <c>(for:)</c> pass, one for all the targets of a revision, or the one a link or click was written in.</summary>
    internal bool OpensScope
    {
      get
      {
        var descriptor = BuildDescriptor();
        return descriptor.Interactions.Count > 0 || descriptor.Loops.Count > 0 || descriptor.Revisions.Count > 0;
      }
    }

    /// <summary>What the changer's <c>(live:)</c> or <c>(after:)</c> asks for, or null when it has neither.</summary>
    internal LiveSpec Live => BuildDescriptor().Live;

    private static bool Execute(HookDescriptor descriptor, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, bool aroundCommand, OwnHook own)
    {
      var builder = output as RenderTreeBuilder;
      bool waits = descriptor.Interactions.Count > 0;
      if (descriptor.Loops.Count > 0)
      {
        if (ctx == null)
        {
          output.Error("(for:) requires a render context with a variable store");
          return true;
        }
        // With nothing to loop over, a link isn't shown either.
        if (descriptor.HasLink && RunNoPasses(descriptor.Loops))
        {
          own?.Plant(builder);
          return true;
        }
      }
      // A hook's transition is on its contents, so what's added to it later
      // doesn't play it, and each pass of a (for:) plays its own.
      if (own != null && builder != null && !waits && descriptor.Revisions.Count == 0)
      {
        var transition = descriptor.Styles.FindAll(layer => layer?.Transition != null);
        descriptor.Styles.RemoveAll(layer => layer?.Transition != null);
        renderHook = Inside(transition, renderHook);
      }
      // One element holds every pass, as reference's renderInto loops inside it.
      // A revision fills its targets again for each instead.
      if (descriptor.Loops.Count > 0 && descriptor.Revisions.Count == 0) renderHook = EachPass(descriptor.Loops, renderHook, ctx, descriptor.PassesReplace || descriptor.Interactions.Exists(spec => spec.LinkText == null && !spec.Once));

      if (waits) RunInteractions(descriptor, output, renderHook, ctx, own);
      else if (descriptor.Revisions.Count > 0)
      {
        own?.Plant(builder);
        if (descriptor.Loops.Count > 0) RunRevisionPasses(descriptor, output, renderHook, ctx);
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
      => EachPass(d.Loops, into => RunRevision(d, into, renderHook, ctx), ctx)(output);

    /// <summary>
    /// <paramref name="render"/>, run for each pass of the (for:) loops, whose
    /// values <see cref="ForRun"/> has picked already, setting <c>it</c>. Where a
    /// render replaces what the hook held, each pass <paramref name="replaces"/>
    /// the one before, as in reference, so the last one is left.
    /// </summary>
    private static System.Action<IRenderOutput> EachPass(List<IterationSpec> loops, System.Action<IRenderOutput> render, MacroContext ctx, bool replaces = false)
      => output => RunPasses(loops, run =>
      {
        if (replaces && output is RenderTreeBuilder builder) builder.CurrentContainer.Children.Clear();
        run(output);
      }, render, ctx);

    /// <summary>
    /// Runs the passes of the (for:) loops, side by side and as many as the
    /// shortest has values, each through <paramref name="show"/>, which is given
    /// what a pass renders.
    /// </summary>
    internal static void RunPasses(List<IterationSpec> loops, System.Action<System.Action<IRenderOutput>> show, System.Action<IRenderOutput> render, MacroContext ctx)
    {
      for (int i = 0; loops.TrueForAll(loop => loop.Items != null && i < loop.Items.Count); i++)
      {
        // A custom macro's (output-data:) or a (goto:) in the loop ends it.
        if (ctx.RenderBlocked) return;
        // Loops multiply when nested, so each pass counts toward the render's budget.
        if (!ctx.TrySpendOnSplice(MacroContext.LoopIterationCost))
        {
          show(output => output.Error(MacroContext.OverBudgetMessage));
          return;
        }
        var failed = loops.Find(loop => loop.Items[i] != null && loop.Items[i].IsError);
        if (failed != null)
        {
          string message = failed.Items[i].ErrorMessage;
          show(output => output.Error(message));
          continue;
        }
        // The iteration's own scope holds the loop variables, so a click armed
        // inside the loop still finds this iteration's values when it fires.
        // `pos` belongs to lambda clauses alone, so the hook can't read it.
        using (ctx.Store.PushTempScope())
          BindAndShow(loops, 0, i, show, render, ctx);
      }
    }

    /// <summary>
    /// Binds the variable of each loop from <paramref name="next"/> on to its
    /// value for this <paramref name="pass"/>, and then shows the hook. A temp
    /// variable just lives in the pass's scope: a binding would take it back out
    /// when the pass ends, before any click could read it.
    /// </summary>
    private static void BindAndShow(List<IterationSpec> loops, int next, int pass, System.Action<System.Action<IRenderOutput>> show, System.Action<IRenderOutput> render, MacroContext ctx)
    {
      for (; next < loops.Count; next++)
      {
        var loop = loops[next];
        if (!loop.ParamIsTemporary)
        {
          using (ctx.Store.PushBinding(loop.ParamName, false, loop.Items[pass])) BindAndShow(loops, next + 1, pass, show, render, ctx);
          return;
        }
        ctx.Store.SetInCurrentScope(loop.ParamName, true, loop.Items[pass]);
      }
      show(output => render?.Invoke(output));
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
      NameTargets(targets, d.HookName);
      StyleTargets(targets, d.Styles, false, liveRoot, ctx);
      RenderInPlace(targets, d.InnerEnchantments, renderHook, liveRoot, ctx);
      FinishTargets(targets, d.Styles, liveRoot, ctx);
    }

    /// <summary>Gives a <c>(hook:)</c>'s <paramref name="name"/> to the hooks among <paramref name="targets"/>, in place of any they have, as reference sets its attributes on what it renders into.</summary>
    internal static void NameTargets(List<RevisionTarget> targets, string name)
    {
      for (int i = 0; name != null && i < targets.Count; i++)
        if (targets[i].Target is RenderHookNode hook && !EnchantmentPass.IsMatchedText(hook)) hook.Name = name;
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
    /// inner <c>(replace:)</c> the rest of the content goes nowhere. What a later
    /// target's <see cref="RevisionMode.Replace"/> took out again never runs:
    /// <c>(append: ?a)+(replace: ?a)[…]</c> runs its content once. Each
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
      var placeholders = PlantPlaceholders(targets, liveRoot, out var cleared);
      var order = OrderOf(placeholders, liveRoot, ctx);
      var spans = placeholders.Count > 1 && liveRoot != null && ctx != null && ctx.UsesCollapsedWhitespace
        ? new CollapsedTargets(placeholders, liveRoot, ctx) : null;
      for (int k = 0; k < order.Count; k++)
      {
        if (ctx != null && ctx.RenderBlocked) return;
        var placeholder = (RenderHookNode)placeholders[order[k]];
        if (cleared.Contains(placeholder)) continue;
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

    private static List<RenderNode> PlantPlaceholders(List<RevisionTarget> targets, RenderRoot liveRoot, out HashSet<RenderNode> cleared)
    {
      var placeholders = new List<RenderNode>(targets.Count);
      var planted = targets.Count > 1 ? new HashSet<RenderNode>() : null;
      cleared = new HashSet<RenderNode>();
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
            if (planted?.Count > 0)
            {
              var inside = new List<RenderNode>();
              RenderNodes.CollectWhere(target, planted.Contains, inside);
              cleared.UnionWith(inside);
            }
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
        planted?.Add(placeholder);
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
    /// <see cref="Interaction"/> on <see cref="MacroContext.Interactions"/> for
    /// each link, click and hover in it
    /// (target query, composed style layers, deferred-hook renderer, mode,
    /// kind, and a stable region id) rather than resolving and wrapping inline.
    /// <see cref="InteractionPass"/> re-resolves and re-wraps it after the body
    /// render and after every dispatch, so a target declared later in the
    /// passage — or created by a click-deferred hook — is still caught. (Eager
    /// apply-time resolution used to miss those.)
    ///
    /// <para>
    /// The hook it's attached to, <paramref name="own"/>, stands empty where
    /// it's written, as reference's disabled <c>&lt;tw-hook&gt;</c> does. It's
    /// tagged with the first one's region id, by which the dispatch finds it in
    /// the live tree, and is filled with the deferred hook's render unless a
    /// revision sends that elsewhere. The composed style layers go on
    /// it then, not on the armed region (reference applies the descriptor's
    /// styles at the event's <c>renderInto</c>); the armed region is styled by
    /// the macro's optional second argument.
    /// </para>
    ///
    /// <para>
    /// A <c>(link:)</c>-family interaction (<see cref="InteractionSpec.LinkText"/>
    /// set) is <em>self-armed</em>: instead of targeting existing content it
    /// plants its own label, armed each pass by tag, in the hook. A
    /// (replace:) of the hook or a (rerun:) takes the link out with the rest.
    /// Only the first link shows now. Each event renders the hook anew, which
    /// shows the first link not used yet, as reference's <c>enablers</c> do, and
    /// so a click that comes before the last link is used has no other effect.
    /// </para>
    /// </summary>
    private static void RunInteractions(HookDescriptor d, IRenderOutput output, System.Action<IRenderOutput> renderHook, MacroContext ctx, OwnHook own)
    {
      if (ctx == null) { output.Error("interaction changers require a render context"); return; }

      // Snapshot the composed style layers; the dispatch clones them again
      // when rendering, so these stay an immutable template across passes.
      var styles = new List<StyleSpec>(d.Styles.Count);
      for (int i = 0; i < d.Styles.Count; i++) styles.Add(d.Styles[i]?.Clone());

      // A link doesn't lift what holds the hook back, a false condition or a click.
      bool linkShowsNothing = !d.Enabled || d.AwaitsEvent;
      var scopes = ctx.Store.CaptureScopeChain();
      var links = d.HasLink ? new List<Interaction>() : null;
      var armed = new List<Interaction>();
      string hookId = null;
      for (int i = 0; i < d.Interactions.Count; i++)
      {
        var spec = d.Interactions[i];
        bool isLink = spec.LinkText != null;
        if (spec.HookTarget == null && spec.StringTarget == null && !isLink) continue;
        string regionId = ctx.AllocateRegionId();
        if (hookId == null) hookId = regionId;
        var waiting = new Interaction
        {
          Target = spec.HookTarget,
          StringTarget = spec.StringTarget,
          LabelTarget = isLink,
          Label = spec.LinkText,
          LabelIsVerbatim = spec.LinkIsVerbatim,
          Links = links,
          Kind = spec.Kind,
          Revisions = d.Revisions.Count > 0 ? d.Revisions : null,
          Once = spec.Once,
          RevealMode = spec.RevealMode ?? (spec.Once ? RevisionMode.Append : RevisionMode.Replace),
          ArmChanger = spec.ArmChanger,
          ArmLambda = spec.ArmLambda,
          Styles = styles,
          HookName = d.HookName,
          InnerEnchantments = d.InnerEnchantments,
          Loops = d.Loops,
          ThenGoto = spec.ThenGoto,
          Move = spec.ThenGoto != null ? d.PassageMove : null,
          KeepsLabel = isLink && !spec.Once && spec.RevealMode == RevisionMode.Replace,
          ShowsNothing = isLink && linkShowsNothing,
          RenderDeferredHook = renderHook,
          HiddenOnceUsed = isLink && linkShowsNothing ? own?.HiddenOnceUsed : null,
          TempScopes = scopes,
          HookRegionId = hookId,
          RegionId = regionId
        };
        if (isLink) links.Add(waiting);
        if (!isLink || links.Count == 1 && own?.HoldsLinkBack != true) armed.Add(waiting);
      }
      if (hookId == null) return;

      bool usesHook = links != null || d.Revisions.Count == 0;
      if (own == null && usesHook) own = new OwnHook(null, Ast.Body.HookAnchor.None, null, null);
      if (own != null && output is RenderTreeBuilder builder)
      {
        var hook = own.Open(builder);
        if (usesHook) hook.RevealRegionId = hookId;
        if (links != null && !own.HoldsLinkBack) BodyRenderer.PlantLink(builder, links[0].RegionId, links[0].Label, ctx, links[0].LabelIsVerbatim);
        own.Close(builder);
      }
      for (int i = 0; i < armed.Count; i++) ctx.Arm(armed[i]);
    }

    /// <summary>
    /// Takes the links out of <paramref name="d"/> whose passage doesn't exist,
    /// and gives what shows in the hook's place because of one: its label and
    /// the error. Null when there's none.
    /// </summary>
    private static System.Action<IRenderOutput> TakeBrokenLinks(HookDescriptor d, MacroContext ctx)
    {
      System.Action<IRenderOutput> shown = null;
      for (int i = d.Interactions.Count - 1; ctx != null && i >= 0; i--)
      {
        var spec = d.Interactions[i];
        var missing = spec.ThenGoto != null ? ctx.MissingPassageError("link to", spec.ThenGoto) : null;
        if (missing == null) continue;
        d.Interactions.RemoveAt(i);
        if (shown == null) shown = into => PrintBrokenLink(spec, missing.ErrorMessage, into, ctx);
      }
      return shown;
    }

    private static void PrintBrokenLink(InteractionSpec link, string error, IRenderOutput output, MacroContext ctx)
    {
      BodyRenderer.PrintLabel(link.LinkText, output, ctx, link.LinkIsVerbatim);
      output.Error(error);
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
      if (_transitionDeferred && !descriptor.AwaitsEvent) t.Transition = null;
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

    /// <summary>The transition fields composed into it, or null.</summary>
    internal StyleSpec Transition => BuildDescriptor().Transition;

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

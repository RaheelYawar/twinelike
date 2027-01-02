using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// Aggregated description of how a single hook should render. Each
  /// <see cref="Changer"/> in the composition pipeline mutates fields here via
  /// its patches; the renderer executes against the finished descriptor.
  ///
  /// <para>
  /// Modelled after the descriptor object in the reference Harlowe JS
  /// implementation, where every changer macro is a function that takes a
  /// descriptor and updates it (styles, source content, transitions,
  /// loopVars, etc.). Keeping that shape here lets future changer kinds —
  /// transitions, source-rewriting <c>(replace:)</c>, hook-name targeting —
  /// drop in by adding fields here and a new patch type, without re-breaking
  /// <see cref="Changer.Apply"/>.
  /// </para>
  /// </summary>
  public class HookDescriptor
  {
    /// <summary>
    /// Whether the hook renders at all. Conditional changers AND their decision
    /// into this (reference's <c>d.enabled &amp;&amp;= expr</c> in
    /// <c>ts/macrolib/stylechangers.ts</c>); a false value suppresses the whole
    /// application — styles, iteration, revision, and interaction alike.
    /// </summary>
    public bool Enabled = true;

    /// <summary>From <c>(action:)</c>: what the player does to a link this is given to, or null.</summary>
    public InteractionKind? Action;

    /// <summary>The passage transitions in <see cref="Transition"/>.</summary>
    internal PassageMove PassageMove
      => Transition == null ? Runtime.PassageMove.Plain : new PassageMove(Transition.TransitionDepart, Transition.TransitionArrive, Transition.TransitionTime);

    /// <summary>
    /// Styling layers, in the order the patches added them. Once every patch has
    /// run, <see cref="Changer"/> merges them into one, later styles winning, as
    /// reference puts them all on the hook's one element, then adds
    /// <see cref="Transition"/> inside it. So the finished descriptor holds two
    /// at most, outermost first.
    /// </summary>
    public List<StyleSpec> Styles = new List<StyleSpec>();

    /// <summary>
    /// The transition fields the <c>(transition:)</c> family set, merged into one
    /// layer, later values winning, as reference keeps them on one descriptor.
    /// A copy joins <see cref="Styles"/> as the innermost layer once every patch
    /// has run, if it names a transition. Its depart and arrive fields count only
    /// on a passage link or in its label (<see cref="StyleSpec.PassageLink"/>),
    /// and so does a time on its own. Null when none was given.
    /// </summary>
    public StyleSpec Transition;

    /// <summary>
    /// What a <c>(live:)</c> or <c>(after:)</c> changer asks for. The hook
    /// doesn't show when it's written, and <see cref="StorySession.Tick(double)"/>
    /// renders it later. Null for an ordinary hook.
    /// </summary>
    public LiveSpec Live;

    /// <summary>
    /// The <c>(for:)</c> loops the hook's contents render in, side by side:
    /// each pass binds <see cref="IterationSpec.ParamName"/> of every one to its
    /// next item, until the shortest runs out. Empty for non-loop changers.
    /// </summary>
    public List<IterationSpec> Loops = new List<IterationSpec>();

    /// <summary>True for a <c>(live:)</c> hook's render, which replaces what's in the hook, so that each pass of <see cref="Loops"/> replaces the last.</summary>
    internal bool PassesReplace;

    /// <summary>
    /// When non-empty, the changer is a revision changer (<c>(replace:)</c> /
    /// <c>(append:)</c> / <c>(prepend:)</c>): instead of rendering its hook
    /// inline, the renderer renders it into each of the targeted nodes already
    /// present in the render tree. One entry
    /// per target — the macros are variadic (<c>(replace: ?a, "text")</c>), and
    /// composed revision changers accumulate here rather than overwrite,
    /// mirroring reference's <c>desc.newTargets</c> list of
    /// <c>{target, append}</c> pairs (<c>ts/macrolib/enchantments.ts</c>), so
    /// <c>(append: ?a) + (prepend: ?b)</c> carries both with their own modes.
    /// </summary>
    public List<RevisionSpec> Revisions = new List<RevisionSpec>();

    /// <summary>
    /// The <c>(enchant-in:)</c> family's enchantments, which work inside the
    /// hook once it has rendered, whatever it holds later.
    /// </summary>
    public List<Enchantment> InnerEnchantments = new List<Enchantment>();

    /// <summary>
    /// The links, clicks and hovers the hook waits for (<c>(link:)</c>,
    /// <c>(click:)</c>, <c>(mouseover-append:)</c>), in the order composed: the
    /// renderer wraps each one's target in a
    /// <see cref="Rendering.RenderInteractiveNode"/> and registers a handler that
    /// the session fires on <see cref="StorySession.DispatchEvent"/>. Links show
    /// one after another, each in the place of the last, while every click waits
    /// at once. Empty for ordinary changers.
    /// </summary>
    public List<InteractionSpec> Interactions = new List<InteractionSpec>();

    /// <summary>Whether a <c>(link:)</c> or its kin is among the <see cref="Interactions"/>.</summary>
    internal bool HasLink => Interactions.Exists(spec => spec.LinkText != null);

    /// <summary>Whether a click or hover on something else on the page is among the <see cref="Interactions"/>, which holds the hook back until then.</summary>
    internal bool AwaitsEvent => Interactions.Exists(spec => spec.LinkText == null);

    /// <summary>Set by <c>(after-error:)</c>: the hook waits for an error to show.</summary>
    public bool AwaitsError;

    /// <summary>What the <c>(append-with:)</c> family adds to the hook's contents, in the order composed.</summary>
    public List<ContentPatch> Content = new List<ContentPatch>();

    /// <summary>
    /// Set by <c>(verbatim:)</c>: the hook shows its source as plain text
    /// instead of rendering it, and a command shows what it would print.
    /// </summary>
    public bool Verbatim;

    /// <summary>
    /// Set by <c>(collapse:)</c>: the hook's whitespace collapses as inside
    /// <c>{…}</c>, and a command's printed text collapses with it.
    /// </summary>
    public bool Collapses;

    /// <summary>
    /// Set by <c>(hook:)</c>: the name the hook takes, in place of any it was
    /// written with, already insensitive. The last <c>(hook:)</c> composed wins.
    /// </summary>
    public string HookName;
  }

  /// <summary>
  /// The patch <c>(output:)</c> adds. It changes nothing on the descriptor: the
  /// renderer sees it on the changer and captures the hook as a custom command,
  /// and when that command runs the rest of the changer applies as usual.
  /// </summary>
  public sealed class OutputPatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor) { }

    public override bool Equals(object obj) => obj is OutputPatch;

    public override int GetHashCode() => typeof(OutputPatch).GetHashCode();
  }

  /// <summary>
  /// What a <c>(live:)</c>, <c>(after:)</c>, <c>(event:)</c> or <c>(more:)</c>
  /// changer leaves on a descriptor, reference's <c>d.data.live</c>. Each
  /// replaces the whole field, so in a composition the last one wins, as in
  /// reference.
  /// </summary>
  public sealed class LiveSpec
  {
    /// <summary><c>(live:)</c>'s milliseconds between renders, 0 for every frame.</summary>
    public double Delay;

    /// <summary>
    /// <c>(after:)</c>'s time: the hook renders once, on the first frame
    /// <c>time</c> is past it. Null for <c>(live:)</c>.
    /// </summary>
    public double? After;

    /// <summary><c>(after:)</c>'s second number: milliseconds taken off <see cref="After"/> on each frame a key or button is held.</summary>
    public double Skip;

    /// <summary>True for <c>(event:)</c> and <c>(more:)</c>: the hook renders once, on the first frame its condition is true.</summary>
    public bool IsEvent;

    /// <summary><c>(event:)</c>'s <c>when</c> lambda. Null for the others, <c>(more:)</c> too.</summary>
    public LambdaValue When;
  }

  /// <summary>
  /// The loop instruction a <c>(for:)</c> changer leaves on a descriptor.
  /// Names the parameter to bind (and its sigil) plus the items to iterate.
  /// </summary>
  public class IterationSpec
  {
    public LambdaValue Lambda;
    public List<HarloweValue> Items;
    public string ParamName;
    public bool ParamIsTemporary;

    /// <summary>True once the loop's lambda has run over <see cref="Items"/>, which then holds the values it kept.</summary>
    internal bool Picked;
  }

  /// <summary>How a revision changer splices its rendered source into a target.</summary>
  public enum RevisionMode
  {
    /// <summary>Clear the target's content and insert the source — <c>(replace:)</c>.</summary>
    Replace,
    /// <summary>Insert the source after the target's existing content — <c>(append:)</c>.</summary>
    Append,
    /// <summary>Insert the source before the target's existing content — <c>(prepend:)</c>.</summary>
    Prepend
  }

  /// <summary>
  /// One revision instruction a <c>(replace:)</c> / <c>(append:)</c> /
  /// <c>(prepend:)</c> changer leaves on a descriptor — one target with its
  /// splice mode, reference's <c>{target, append}</c> newTarget pair. Exactly
  /// one of <see cref="HookTarget"/> / <see cref="StringTarget"/> is set: a
  /// hook-name query, or a literal substring to find among rendered text. The
  /// target is re-resolved against the live render tree when the changer
  /// applies — it is a query, not a captured node.
  /// </summary>
  public class RevisionSpec
  {
    /// <summary>Hook-name target (<c>(replace: ?cake)</c>). Null when targeting a string.</summary>
    public HookNameValue HookTarget;

    /// <summary>Literal substring target (<c>(replace: "old text")</c>). Null when targeting a hook name.</summary>
    public string StringTarget;

    /// <summary>Whether the source replaces, follows, or precedes the target's content.</summary>
    public RevisionMode Mode;

    /// <summary>
    /// Structural equality on (target, mode) — the identity reference dedups
    /// composed revision changers by (<c>is(target1, target2) &amp;&amp; e === append</c>),
    /// so <c>(replace: ?1) + (replace: ?1, ?2)</c> splices <c>?1</c> once.
    /// Shared by <see cref="RevisionPatch"/>'s value equality.
    /// </summary>
    public bool SameAs(RevisionSpec other)
    {
      if (other == null) return false;
      if (Mode != other.Mode) return false;
      if (StringTarget != other.StringTarget) return false;
      if (HookTarget == null || other.HookTarget == null) return HookTarget == other.HookTarget;
      return HookTarget.Equals(other.HookTarget);
    }
  }

  /// <summary>
  /// The interaction instruction a click/hover changer leaves on a descriptor.
  /// Combines the targeting query (hook name or literal string) with the kind
  /// of event to listen for and what happens to the deferred hook on dispatch:
  /// a plain macro (<c>(click: ?x)</c>, <see cref="Mode"/> null) <em>reveals</em>
  /// the attached hook at the macro's own position, while a combo
  /// (<c>(click-replace: ?x)</c>, <c>(mouseover-append: ?x)</c>, …) splices it
  /// into the target — reference's <c>enchantDesc.rerender</c> distinction in
  /// <c>ts/macrolib/enchantments.ts</c>. The deferred hook itself is held by
  /// the recorded <see cref="Interaction"/>, not here — this spec is the
  /// static description of what kind of interaction the changer represents.
  /// </summary>
  public class InteractionSpec
  {
    /// <summary>Hook-name target. Null when <see cref="StringTarget"/> is set.</summary>
    public HookNameValue HookTarget;

    /// <summary>Literal prose to match (<c>(click: "gold")</c>); each occurrence is wrapped as an armed region per pass. Null when <see cref="HookTarget"/> is set.</summary>
    public string StringTarget;

    /// <summary>Which interaction kind fires the dispatch handler.</summary>
    public InteractionKind Kind;

    /// <summary>
    /// Combo splice mode, or <c>null</c> for the plain macros, whose deferred
    /// hook reveals at the macro's own position instead of rewriting the target.
    /// </summary>
    public RevisionMode? Mode;

    /// <summary>
    /// False for <c>(click-rerun:)</c>: the interaction survives dispatch and
    /// each activation re-renders the deferred hook in place of the previous
    /// run's content (reference's <c>once: false</c> + <c>append: 'replace'</c>).
    /// </summary>
    public bool Once = true;

    /// <summary>
    /// Optional second-argument changer styling the <em>armed</em> region while
    /// it waits (<c>(click: ?hat, (text-style: "bold"))</c>). Must be
    /// enchantable. Null when absent or when <see cref="ArmLambda"/> is set.
    /// </summary>
    public Changer ArmChanger;

    /// <summary>
    /// Optional second-argument <c>via</c> lambda producing the armed-region
    /// changer per match, with <c>pos</c> bound 1-based — the same machinery
    /// as <c>(enchant:)</c>'s lambda form. Null when absent or when
    /// <see cref="ArmChanger"/> is set.
    /// </summary>
    public LambdaValue ArmLambda;

    /// <summary>
    /// Link text for the <c>(link:)</c>-family changers, which <em>create</em>
    /// their own armed label at the macro's position instead of targeting
    /// existing content — reference renders <c>&lt;tw-link&gt;${text}&lt;/tw-link&gt;</c>
    /// in place of the hook (<c>ts/macrolib/links.ts</c>). Null for the
    /// click/hover family; when set, <see cref="HookTarget"/> and
    /// <see cref="StringTarget"/> are null and <see cref="ArmChanger"/> styles
    /// the label.
    /// </summary>
    public string LinkText;

    /// <summary>For <c>(link-reveal-goto:)</c>, the passage the link goes to once its hook has run, or null.</summary>
    public string ThenGoto;

    /// <summary>True when <see cref="LinkText"/> shows as written, being the name of the passage in <see cref="ThenGoto"/>.</summary>
    public bool LinkIsVerbatim;

    /// <summary>
    /// How the dispatch splices each activation's render into the hook the
    /// changer is on. Null derives from <see cref="Once"/> (the click family's
    /// append-once / rerun-replace); the link family sets it explicitly —
    /// reveal/repeat append, replace/rerun replace. A label is in the hook too,
    /// and stays unless a link that works once replaces it.
    /// </summary>
    public RevisionMode? RevealMode;
  }
}

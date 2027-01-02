using System.Collections.Generic;

namespace Harlowe.Runtime
{
  /// <summary>
  /// One mutation step a <see cref="Changer"/> applies to a
  /// <see cref="HookDescriptor"/> during composition. Concrete patch types
  /// must implement structural <see cref="object.Equals(object)"/> so two
  /// changers composed from equivalent patches compare equal.
  /// </summary>
  public interface IChangerPatch
  {
    void Apply(HookDescriptor descriptor);
  }

  /// <summary>
  /// Patch produced by style changers like <c>(text-style:)</c>. Appends one
  /// <see cref="StyleSpec"/> layer to the descriptor's style list, which
  /// <see cref="Changer"/> merges into one once every patch has run. The merge
  /// only reads <see cref="Style"/>, which every changer composed from this
  /// patch shares.
  /// </summary>
  public class StylePatch : IChangerPatch
  {
    public StyleSpec Style;

    public void Apply(HookDescriptor descriptor) => descriptor.Styles.Add(Style ?? new StyleSpec());

    public override bool Equals(object obj)
      => obj is StylePatch other && object.Equals(Style, other.Style);

    public override int GetHashCode() => Style?.GetHashCode() ?? 0;
  }

  /// <summary>
  /// Patch produced by <c>(text-style: "none")</c>: clears any style layers
  /// accumulated by patches that ran earlier in the same composition, of every
  /// kind, as reference's <c>d.styles = []</c> does (<c>(text-style:)</c> in
  /// <c>ts/macrolib/stylechangers.ts</c>). Patches that follow this one still
  /// add their styles normally — composing <c>(text-style: "bold") +
  /// (text-style: "none", "italic")</c> yields italic only.
  ///
  /// <para>A button stays one. Reference's <c>(button:)</c> makes it with a
  /// class, through <c>d.attr</c>, so all it loses is its width and margin,
  /// which leaves it as wide as its container. The CSS of <c>(css:)</c> is in
  /// <c>d.attr</c> too, and stays, as does a <c>(hover-style:)</c>.</para>
  /// </summary>
  public class ClearStylesPatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor)
    {
      var kept = new StyleSpec();
      for (int i = 0; i < descriptor.Styles.Count; i++)
      {
        var style = descriptor.Styles[i];
        if (style?.Button != null) kept.Button = new ButtonSpec(100, null);
        if (style?.Css != null) kept.Css += style.Css;
        kept.Hover = style?.Hover ?? kept.Hover;
      }
      descriptor.Styles.Clear();
      if (!kept.IsEmpty) descriptor.Styles.Add(kept);
    }

    public override bool Equals(object obj) => obj is ClearStylesPatch;

    public override int GetHashCode() => -1;
  }

  /// <summary>Which conditional macro produced a <see cref="ConditionalPatch"/>. Only distinguishes structural equality — <c>(unless:false)</c> is not <c>(if:true)</c>, matching reference changer equality, which compares <c>macroName</c>. <c>(else:)</c>/<c>(else-if:)</c> bake to <see cref="If"/>-kind patches (<see cref="Changer.FromBakedConditional(bool)"/>) so a stored one is structurally identical to its reloaded form.</summary>
  public enum ConditionalKind
  {
    If,
    Unless
  }

  /// <summary>
  /// Patch produced by the conditional changers <c>(if:)</c> / <c>(unless:)</c> /
  /// <c>(else-if:)</c> / <c>(else:)</c>. ANDs its decision into
  /// <see cref="HookDescriptor.Enabled"/>, mirroring reference Harlowe's
  /// changer-apply functions in <c>ts/macrolib/stylechangers.ts</c>
  /// (<c>(d, expr) =&gt; {d.enabled &amp;&amp;= expr}</c>) — which is what lets
  /// <c>(if: $cond) + (text-style: "bold")</c> compose. <see cref="Value"/> is
  /// the fully-resolved show/hide decision: <c>(unless:)</c> negates its
  /// argument and <c>(else-if:)</c>/<c>(else:)</c> combine theirs with the
  /// pairing state before constructing the patch.
  /// </summary>
  public class ConditionalPatch : IChangerPatch
  {
    public ConditionalKind Kind;
    public bool Value;

    public void Apply(HookDescriptor descriptor)
      => descriptor.Enabled = descriptor.Enabled && Value;

    public override bool Equals(object obj)
      => obj is ConditionalPatch other && Kind == other.Kind && Value == other.Value;

    public override int GetHashCode() => ((int)Kind * 397) ^ (Value ? 1 : 0);
  }

  /// <summary>
  /// Patch produced by the <c>(transition:)</c> family. Each sets one
  /// transition field, merged into the descriptor's single transition layer, so
  /// <c>(t8n: "fade") + (t8n-time: 2s)</c> is one layer with both and
  /// <c>(t8n: "fade") + (t8n: "pulse")</c> pulses.
  /// </summary>
  public class TransitionPatch : IChangerPatch
  {
    /// <summary>The fields this patch sets. Its other fields are unset.</summary>
    public StyleSpec Fields;

    public void Apply(HookDescriptor descriptor)
    {
      var t = descriptor.Transition ?? (descriptor.Transition = new StyleSpec());
      if (Fields.Transition != null) t.Transition = Fields.Transition;
      if (Fields.TransitionTime != null) t.TransitionTime = Fields.TransitionTime;
      if (Fields.TransitionDelay != null) t.TransitionDelay = Fields.TransitionDelay;
      if (Fields.TransitionSkip != null) t.TransitionSkip = Fields.TransitionSkip;
      if (Fields.TransitionDepart != null) t.TransitionDepart = Fields.TransitionDepart;
      if (Fields.TransitionArrive != null) t.TransitionArrive = Fields.TransitionArrive;
    }

    public override bool Equals(object obj) => obj is TransitionPatch other && object.Equals(Fields, other.Fields);

    public override int GetHashCode() => Fields?.GetHashCode() ?? 0;
  }

  /// <summary>Patch produced by <c>(action:)</c>. The last one counts.</summary>
  public class ActionPatch : IChangerPatch
  {
    /// <summary>What the player does to the link.</summary>
    public InteractionKind Kind;

    public void Apply(HookDescriptor descriptor) => descriptor.Action = Kind;

    public override bool Equals(object obj) => obj is ActionPatch other && other.Kind == Kind;

    public override int GetHashCode() => (int)Kind;
  }

  /// <summary>Patch produced by <c>(live:)</c>. Reference's <c>d.data.live = {delay}</c>.</summary>
  public class LivePatch : IChangerPatch
  {
    /// <summary>Milliseconds between renders, 0 for every frame.</summary>
    public double Delay;

    public void Apply(HookDescriptor descriptor) => descriptor.Live = new LiveSpec { Delay = Delay };

    public override bool Equals(object obj) => obj is LivePatch other && other.Delay.Equals(Delay);

    public override int GetHashCode() => Delay.GetHashCode() ^ 0x1ee7;
  }

  /// <summary>Patch produced by <c>(after:)</c>. Reference's <c>d.data.live = {event}</c>, whose event fires once <c>time</c> is past the delay.</summary>
  public class AfterPatch : IChangerPatch
  {
    /// <summary>The <c>time</c>, in milliseconds since the passage was entered, after which the hook renders.</summary>
    public double Delay;

    /// <summary>Milliseconds taken off the delay on each frame a key or button is held, 0 for none.</summary>
    public double Skip;

    public void Apply(HookDescriptor descriptor) => descriptor.Live = new LiveSpec { After = Delay, Skip = Skip };

    public override bool Equals(object obj) => obj is AfterPatch other && other.Delay.Equals(Delay) && other.Skip.Equals(Skip);

    public override int GetHashCode() => (Delay.GetHashCode() * 397) ^ Skip.GetHashCode() ^ 0xaf7e;
  }

  /// <summary>Patch produced by <c>(event:)</c> and <c>(more:)</c>. Reference's <c>d.data.live = {event}</c>.</summary>
  public class EventPatch : IChangerPatch
  {
    /// <summary>The <c>when</c> lambda. Null for <c>(more:)</c>, which waits until the passage has no exits.</summary>
    public LambdaValue When;

    public void Apply(HookDescriptor descriptor) => descriptor.Live = new LiveSpec { IsEvent = true, When = When };

    public override bool Equals(object obj) => obj is EventPatch other && Equals(other.When, When);

    public override int GetHashCode() => (When?.GetHashCode() ?? 0) ^ 0xe7e7;
  }

  /// <summary>
  /// Patch produced by <c>(hidden:)</c>: the hook doesn't render until
  /// <c>(show:)</c> reveals it. Reference's <c>d =&gt; {d.enabled = false}</c>.
  /// </summary>
  public class HiddenPatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor) => descriptor.Enabled = false;

    public override bool Equals(object obj) => obj is HiddenPatch;

    public override int GetHashCode() => -2;
  }

  /// <summary>Patch produced by <c>(test-true:)</c> and <c>(test-false:)</c>, which overrides what came before it.</summary>
  public class EnabledPatch : IChangerPatch
  {
    public bool Value;

    public void Apply(HookDescriptor descriptor) => descriptor.Enabled = Value;

    public override bool Equals(object obj) => obj is EnabledPatch other && other.Value == Value;

    public override int GetHashCode() => Value ? -7 : -8;
  }

  /// <summary>Patch produced by <c>(after-error:)</c>.</summary>
  public class AfterErrorPatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor)
    {
      descriptor.Enabled = false;
      descriptor.AwaitsError = true;
    }

    public override bool Equals(object obj) => obj is AfterErrorPatch;

    public override int GetHashCode() => -9;
  }

  /// <summary>Patch produced by <c>(append-with:)</c> and its kin: markup that joins the hook's contents, or replaces them.</summary>
  public class ContentPatch : IChangerPatch
  {
    public RevisionMode Mode;

    /// <summary>The markup as written.</summary>
    public string Source;

    /// <summary>The same, parsed.</summary>
    public List<Ast.Body.IBodyNode> Children;

    public void Apply(HookDescriptor descriptor) => descriptor.Content.Add(this);

    public override bool Equals(object obj) => obj is ContentPatch other && other.Mode == Mode && other.Source == Source;

    public override int GetHashCode() => ((int)Mode * 397) ^ (Source?.GetHashCode() ?? 0);
  }

  /// <summary>Patch produced by <c>(verbatim:)</c>: the hook shows its source as text, as reference's <c>d.verbatim = true</c> does.</summary>
  public class VerbatimPatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor) => descriptor.Verbatim = true;

    public override bool Equals(object obj) => obj is VerbatimPatch;

    public override int GetHashCode() => -3;
  }

  /// <summary>Patch produced by <c>(hook:)</c>: the hook takes <see cref="Name"/>, as reference's <c>d.attr.push({name})</c> names the element.</summary>
  public class HookNamePatch : IChangerPatch
  {
    public string Name;

    public void Apply(HookDescriptor descriptor) => descriptor.HookName = Name;

    public override bool Equals(object obj) => obj is HookNamePatch other && other.Name == Name;

    public override int GetHashCode() => Name?.GetHashCode() ?? -5;
  }

  /// <summary>Patch produced by <c>(collapse:)</c>: the hook's whitespace collapses, as reference's <c>{ collapsing: true }</c> attribute makes it.</summary>
  public class CollapsePatch : IChangerPatch
  {
    public void Apply(HookDescriptor descriptor) => descriptor.Collapses = true;

    public override bool Equals(object obj) => obj is CollapsePatch;

    public override int GetHashCode() => -4;
  }

  /// <summary>
  /// Patch produced by <c>(for:)</c>. Sets the descriptor's iteration spec. In
  /// <c>(for:)+(for:)</c> the later replaces the earlier, where reference runs
  /// both side by side.
  /// </summary>
  public class IterationPatch : IChangerPatch
  {
    public IterationSpec Iteration;

    /// <summary>Adds the loop, in the place of an earlier one over the same variable.</summary>
    public void Apply(HookDescriptor descriptor)
    {
      if (Iteration == null) return;
      descriptor.Loops.RemoveAll(loop => loop.ParamName == Iteration.ParamName && loop.ParamIsTemporary == Iteration.ParamIsTemporary);
      descriptor.Loops.Add(Iteration);
    }

    public override bool Equals(object obj)
    {
      if (!(obj is IterationPatch other)) return false;
      if (Iteration == null || other.Iteration == null) return Iteration == other.Iteration;
      // Lambda identity (reference) + items list equality — matches
      // LambdaValue's equality discipline.
      if (!ReferenceEquals(Iteration.Lambda, other.Iteration.Lambda)) return false;
      if (Iteration.ParamName != other.Iteration.ParamName) return false;
      if (Iteration.ParamIsTemporary != other.Iteration.ParamIsTemporary) return false;
      var a = Iteration.Items;
      var b = other.Iteration.Items;
      if (a == null || b == null) return a == b;
      if (a.Count != b.Count) return false;
      for (int i = 0; i < a.Count; i++) if (!a[i].Equals(b[i])) return false;
      return true;
    }

    public override int GetHashCode()
    {
      int h = 17;
      if (Iteration?.Lambda != null) h = (h * 397) ^ Iteration.Lambda.GetHashCode();
      if (Iteration?.ParamName != null) h = (h * 397) ^ Iteration.ParamName.GetHashCode();
      h = (h * 397) ^ (Iteration?.Items?.Count ?? 0);
      return h;
    }
  }

  /// <summary>
  /// Patch produced by the revision macros <c>(replace:)</c> / <c>(append:)</c>
  /// / <c>(prepend:)</c>. Carries one <see cref="RevisionSpec"/> per target
  /// argument (the macros are variadic) and <em>appends</em> them to the
  /// descriptor's list rather than overwriting — reference pushes onto
  /// <c>desc.newTargets</c>, deduplicating identical (target, mode) pairs so
  /// <c>(replace: ?1) + (replace: ?1, ?2)</c> revises <c>?1</c> once. The
  /// renderer then renders the changer's hook into every targeted tree node
  /// instead of inline.
  /// </summary>
  public class RevisionPatch : IChangerPatch
  {
    public List<RevisionSpec> Revisions;

    public void Apply(HookDescriptor descriptor)
    {
      if (Revisions == null) return;
      // Only what an earlier changer targets is left out: (append: ?a, ?a) adds twice.
      int earlier = descriptor.Revisions.Count;
      for (int i = 0; i < Revisions.Count; i++)
      {
        bool duplicate = false;
        for (int j = 0; j < earlier; j++)
          if (descriptor.Revisions[j].SameAs(Revisions[i])) { duplicate = true; break; }
        if (!duplicate) descriptor.Revisions.Add(Revisions[i]);
      }
    }

    public override bool Equals(object obj)
    {
      if (!(obj is RevisionPatch other)) return false;
      if (Revisions == null || other.Revisions == null) return Revisions == other.Revisions;
      if (Revisions.Count != other.Revisions.Count) return false;
      for (int i = 0; i < Revisions.Count; i++)
        if (!Revisions[i].SameAs(other.Revisions[i])) return false;
      return true;
    }

    public override int GetHashCode()
    {
      int h = 31;
      if (Revisions != null)
      {
        for (int i = 0; i < Revisions.Count; i++)
        {
          var r = Revisions[i];
          h = (h * 397) ^ (int)r.Mode;
          if (r.StringTarget != null) h = (h * 397) ^ r.StringTarget.GetHashCode();
          if (r.HookTarget != null) h = (h * 397) ^ r.HookTarget.GetHashCode();
        }
      }
      return h;
    }
  }

  /// <summary>
  /// What <c>(enchant-in:)</c>, <c>(link-style:)</c>, <c>(line-style:)</c> and
  /// <c>(char-style:)</c> make: an enchantment that only works inside the hook
  /// the changer is attached to. Reference keeps them in the descriptor's
  /// <c>innerEnchantments</c>.
  /// </summary>
  public class InnerEnchantmentPatch : IChangerPatch
  {
    /// <summary>The target and the changer. Each hook gets its own copy.</summary>
    public Enchantment Enchantment;

    public void Apply(HookDescriptor descriptor)
    {
      if (Enchantment != null) descriptor.InnerEnchantments.Add(Enchantment);
    }

    public override bool Equals(object obj)
      => obj is InnerEnchantmentPatch other && Equals(Enchantment?.Target, other.Enchantment?.Target)
         && Enchantment?.StringTarget == other.Enchantment?.StringTarget
         && Equals(Enchantment?.Changer, other.Enchantment?.Changer) && Equals(Enchantment?.Lambda, other.Enchantment?.Lambda);

    public override int GetHashCode()
      => 37 ^ (Enchantment?.Target?.GetHashCode() ?? Enchantment?.StringTarget?.GetHashCode() ?? 0);
  }

  /// <summary>
  /// Patch produced by the click/hover macros (<c>(click:)</c>,
  /// <c>(mouseover-append:)</c>, …). Sets the descriptor's interaction spec —
  /// the changer then wraps the targeted nodes in
  /// <see cref="Rendering.RenderInteractiveNode"/>s and registers a deferred handler
  /// the session fires on <see cref="StorySession.DispatchEvent"/>.
  /// </summary>
  public class InteractionPatch : IChangerPatch
  {
    public InteractionSpec Interaction;

    /// <summary>Adds it, and for a <c>(click-replace:)</c> or its kin, the revision of its target.</summary>
    public void Apply(HookDescriptor descriptor)
    {
      if (Interaction == null) return;
      descriptor.Interactions.Add(Interaction);
      if (Interaction.Mode != null)
        descriptor.Revisions.Add(new RevisionSpec { HookTarget = Interaction.HookTarget, StringTarget = Interaction.StringTarget, Mode = Interaction.Mode.Value });
    }

    public override bool Equals(object obj)
    {
      if (!(obj is InteractionPatch other)) return false;
      var a = Interaction;
      var b = other.Interaction;
      if (a == null || b == null) return a == b;
      if (a.Kind != b.Kind) return false;
      if (a.Mode != b.Mode) return false;
      if (a.Once != b.Once) return false;
      if (a.StringTarget != b.StringTarget) return false;
      if (a.LinkText != b.LinkText || a.ThenGoto != b.ThenGoto) return false;
      if (a.RevealMode != b.RevealMode) return false;
      if (a.HookTarget == null || b.HookTarget == null)
        return a.HookTarget == b.HookTarget;
      return a.HookTarget.Equals(b.HookTarget);
    }

    public override int GetHashCode()
    {
      int h = 41;
      if (Interaction != null)
      {
        h = (h * 397) ^ (int)Interaction.Kind;
        // Nullable hash (0 for null) — an unwrapping (int) cast would throw
        // for the plain macros, whose Mode is null.
        h = (h * 397) ^ Interaction.Mode.GetHashCode();
        h = (h * 397) ^ Interaction.Once.GetHashCode();
        if (Interaction.StringTarget != null) h = (h * 397) ^ Interaction.StringTarget.GetHashCode();
        if (Interaction.LinkText != null) h = (h * 397) ^ Interaction.LinkText.GetHashCode();
        if (Interaction.HookTarget != null) h = (h * 397) ^ Interaction.HookTarget.GetHashCode();
      }
      return h;
    }
  }
}

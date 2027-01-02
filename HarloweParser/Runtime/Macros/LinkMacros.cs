using System.Collections.Generic;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// One <c>(link:)</c>-family changer: <c>(name: text, [changer])[deferred]</c>.
  /// Unlike the click/hover family — which arms <em>existing</em> content —
  /// these create their own link-shaped armed label in place of the attached
  /// hook, and the click reveals the hook at that spot. The four variants
  /// differ in what survives the click (reference's <c>clickEvent</c> branches
  /// in <c>ts/macrolib/links.ts</c>):
  /// <list type="bullet">
  /// <item><c>(link:)</c>/<c>(link-replace:)</c> — the content replaces the
  /// link (label nested inside the reveal anchor). Single-use.</item>
  /// <item><c>(link-reveal:)</c>/<c>(link-append:)</c> — the label stays as
  /// plain text, content appends after it. Single-use.</item>
  /// <item><c>(link-repeat:)</c> — stays clickable; each activation appends
  /// another run of the hook.</item>
  /// <item><c>(link-rerun:)</c> — stays clickable; each activation replaces
  /// the previous run's content, label untouched.</item>
  /// </list>
  /// Signature <c>[String, optional(Changer)]</c>: the optional changer styles
  /// the <em>link</em> (the armed region), while changers composed onto the
  /// macro style only the revealed hook — reference: "exempt from all changers
  /// that would normally apply to the hook". Registered six times in
  /// <see cref="StandardMacros"/>.
  /// </summary>
  public class LinkMacro : IMacro
  {
    private readonly string _name;
    private readonly RevisionMode _revealMode;
    private readonly bool _once;

    public LinkMacro(string name, RevisionMode revealMode, bool once)
    {
      _name = name;
      _revealMode = revealMode;
      _once = once;
    }

    public string Name => _name;
    public int MinArgs => 1;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      string display = "(" + _name + ":)";
      var error = LinkMacroSupport.ValidateText(args[0], display, out var text);
      if (error != null) return error;

      Changer armChanger = null;
      if (args.Count > 1)
      {
        var v = args[1];
        if (v.Kind != HarloweValueKind.Changer)
          return HarloweValue.OfError($"{display} requires a changer as its optional second argument, got {v.Kind}");
        if (!v.AsChanger.CanEnchant)
          return HarloweValue.OfError($"The changer given to {display} can't be (or include) a revision, enchantment, or interaction changer like (replace:), (click:), or (link:).");
        armChanger = v.AsChanger;
      }

      return HarloweValue.OfChanger(Changer.FromInteraction(new InteractionSpec
      {
        Kind = InteractionKind.Click,
        Once = _once,
        LinkText = text,
        RevealMode = _revealMode,
        ArmChanger = armChanger
      }));
    }
  }

  /// <summary>
  /// <c>(link-goto: text, [passage])</c>. Returns a command that renders a plain
  /// navigation link when it reaches prose — reference: "the link syntax is,
  /// essentially, a syntactic shorthand for (link-goto:)", and the command goes
  /// through <see cref="BodyRenderer.Visit(Ast.Body.LinkNode)"/> so the two
  /// behave the same, broken links and variable targets included. The passage
  /// name defaults to the text (<c>(link-goto: "Cellar")</c> ≡ <c>[[Cellar]]</c>).
  /// </summary>
  public class LinkGotoMacro : IMacro
  {
    public string Name => "link-goto";
    public int MinArgs => 1;
    public int MaxArgs => 2;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = LinkMacroSupport.ValidateText(args[0], "(link-goto:)", out var text);
      if (error != null) return error;

      string passage = text;
      if (args.Count > 1)
      {
        var v = args[1];
        if (v.Kind != HarloweValueKind.String)
          return HarloweValue.OfError($"(link-goto:) requires a passage name String as its second argument, got {v.Kind}");
        passage = v.AsString;
      }
      var command = CommandValue.ForLink(text, passage);
      command.LinkHasOneArgument = args.Count == 1;
      return HarloweValue.OfCommand(command);
    }
  }

  /// <summary>
  /// <c>(link-reveal-goto: text, [passage], [changer])</c>: a link that runs its
  /// hook and then goes to the passage, unless the hook has moved the story
  /// itself. The passage is found as a <c>(link-goto:)</c>'s is, and one that
  /// doesn't exist leaves a broken link in the hook's place
  /// (<c>link-reveal-goto</c> in <c>ts/macrolib/links.ts</c>).
  /// </summary>
  public class LinkRevealGotoMacro : IMacro
  {
    public string Name => "link-reveal-goto";
    public int MinArgs => 1;
    public int MaxArgs => 3;

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context)
    {
      var error = LinkMacroSupport.ValidateText(args[0], "(link-reveal-goto:)", out var text);
      if (error != null) return error;

      string passage = string.Empty;
      int next = 1;
      if (args.Count > next && args[next].Kind == HarloweValueKind.String) passage = args[next++].AsString;
      Changer armChanger = null;
      if (args.Count > next)
      {
        var v = args[next++];
        if (v.Kind != HarloweValueKind.Changer)
          return HarloweValue.OfError($"(link-reveal-goto:) requires a passage name String and then a changer after its text, got {v.Kind}");
        if (!v.AsChanger.CanEnchant)
          return HarloweValue.OfError("The changer given to (link-reveal-goto:) can't be (or include) a revision, enchantment, or interaction changer like (replace:), (click:), or (link:).");
        armChanger = v.AsChanger;
      }
      if (args.Count > next) return HarloweValue.OfError("(link-reveal-goto:) takes one changer, after the passage name.");

      if (passage.Length == 0) passage = text;
      bool exact = passage == text && context.PassageExists != null && context.PassageExists(text);
      if (!exact && context.Invoker is MacroRegistry registry)
      {
        passage = BodyRenderer.ResolveTarget(passage, registry, context, out string problem);
        if (problem != null) return HarloweValue.OfError(problem);
      }
      return HarloweValue.OfChanger(Changer.FromInteraction(new InteractionSpec
      {
        Kind = InteractionKind.Click,
        Once = true,
        LinkText = text,
        LinkIsVerbatim = exact,
        ThenGoto = passage,
        RevealMode = RevisionMode.Append,
        ArmChanger = armChanger
      }));
    }
  }

  /// <summary>
  /// <c>(link-undo: text, [alt])</c>. Renders a link-shaped armed label that
  /// undoes the current turn when activated — the label-only sibling of the
  /// <c>(link:)</c> changers, dispatched through the same undo branch as
  /// <c>(click-undo:)</c>. When there is no past turn, shows the optional
  /// <c>alt</c> string instead (or nothing), as markup, which reference gives
  /// the command's descriptor as its <c>source</c> — it shows the second
  /// string rather than erroring, unlike <c>(click-undo:)</c>. When
  /// <c>(forget-undos:)</c> later erases every turn that could be undone, the
  /// link becomes that string too (<see cref="ShowAlternatives"/>).
  /// </summary>
  public class LinkUndoMacro : IMacro, ICommandCheck
  {
    public string Name => "link-undo";
    public int MinArgs => 1;
    public int MaxArgs => 2;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context) => Validate(args, out _, out _);

    /// <summary>True when the command shows its link, false when nothing can be undone and it shows its second string.</summary>
    internal static bool ShowsLink(MacroContext context) => context.CanUndo == null || context.CanUndo();

    private static HarloweValue Validate(List<HarloweValue> args, out string text, out string alt)
    {
      alt = string.Empty;
      var error = LinkMacroSupport.ValidateText(args[0], "(link-undo:)", out text);
      if (error != null) return error;
      if (args.Count > 1)
      {
        var v = args[1];
        if (v.Kind != HarloweValueKind.String)
          return HarloweValue.OfError($"(link-undo:) requires a String as its second argument, got {v.Kind}");
        alt = v.AsString;
      }
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => Show(args, context, ShowsLink(context), null);

    /// <summary>
    /// Plants the link, or without <paramref name="link"/> gives the second
    /// string. <paramref name="attached"/> is the changer written before the
    /// command, or null, whose <c>(transition:)</c> plays on that string if it
    /// takes the link's place later.
    /// </summary>
    internal static HarloweValue Show(List<HarloweValue> args, MacroContext context, bool link, Changer attached)
    {
      var error = Validate(args, out var text, out var alt);
      if (error != null) return error;

      if (context.Output == null)
        return HarloweValue.OfError("(link-undo:) can only be used in passage prose in this engine");

      // Markup, which the renderer prints as (print:)'s, measured on 3.3.9.
      if (!link)
        return alt.Length > 0 ? HarloweValue.OfString(alt) : null;

      // Outside a tree-building render (a bare buffer in standalone tests)
      // there is nothing to arm — degrade to the visible label.
      if (!(context.Output is Rendering.RenderTreeBuilder builder))
      {
        BodyRenderer.PrintLabel(text, context.Output, context);
        return null;
      }

      string regionId = context.AllocateRegionId();
      BodyRenderer.PlantLink(builder, regionId, text, context).IsUndoLabel = true;
      context.Interactions.Add(new Interaction
      {
        Order = context.NextWrapOrder(),
        LabelTarget = true,
        Kind = InteractionKind.Click,
        Undo = true,
        UndoAlternative = alt,
        Styles = attached?.TransitionLayers(),
        TempScopes = context.Store?.CaptureScopeChain(),
        RegionId = regionId
      });
      return null;
    }

    /// <summary>
    /// Replaces each <c>(link-undo:)</c> link, on the page or in an open dialog, with its second string,
    /// as markup, once nothing can be undone: reference's
    /// <c>forgetUndosEvent</c>, which <c>(forget-undos:)</c> fires when it erases
    /// the last past turn. The link stops being one, and what was around only the
    /// link goes with it (<see cref="Rendering.TargetWraps.TakeOffLink"/>).
    /// </summary>
    internal static void ShowAlternatives(MacroContext context)
    {
      if (context.Interactions == null) return;
      var links = new List<Interaction>();
      for (int i = 0; i < context.Interactions.Count; i++)
        if (context.Interactions[i].Undo && context.Interactions[i].LabelTarget) links.Add(context.Interactions[i]);
      for (int i = 0; i < links.Count; i++) context.Interactions.Remove(links[i]);
      if (context.LiveRoot == null) return;
      ShowAlternativesIn(links, context.LiveRoot, context);
      for (int i = 0; i < context.DialogRoots.Count; i++) ShowAlternativesIn(links, context.DialogRoots[i], context);
    }

    private static void ShowAlternativesIn(List<Interaction> links, Rendering.RenderRoot root, MacroContext context)
    {
      var parents = new Rendering.NodeParents(root);
      for (int i = 0; i < links.Count; i++)
      {
        if (context.RenderBlocked) return;
        var link = links[i];
        var labels = new List<Rendering.RenderNode>();
        Rendering.RenderNodes.CollectWhere(root,
          n => n is Rendering.RenderHookNode h && h.LabelRegionId == link.RegionId, labels);
        var places = new List<Changer.RevisionTarget>(labels.Count);
        for (int j = 0; j < labels.Count; j++)
        {
          var label = (Rendering.RenderHookNode)labels[j];
          Rendering.TargetWraps.TakeOffLink(parents, label);
          Rendering.TargetWraps.TakeOffOwn(parents, label);
          label.LabelRegionId = null;
          label.IsUndoLabel = false;
          places.Add(new Changer.RevisionTarget(label, RevisionMode.Replace, link.Styles));
        }
        string alternative = link.UndoAlternative ?? string.Empty;
        using (link.TempScopes != null ? context.Store?.EnterScopeChain(link.TempScopes) : null)
          Changer.RenderInPlace(places, null, output => BodyRenderer.PrintMarkup(alternative, output, context), root, context);
      }
    }
  }

  /// <summary>Shared first-argument validation for the <c>(link:)</c> family.</summary>
  internal static class LinkMacroSupport
  {
    /// <summary>The first of reference's <c>emptyLinkTextMessages</c>.</summary>
    internal const string EmptyTextMessage = "Links can't have empty strings for their displayed text.";

    /// <summary>Validate the link-text argument: a non-empty String.</summary>
    public static HarloweValue ValidateText(HarloweValue value, string macroName, out string text)
    {
      text = null;
      if (value.Kind != HarloweValueKind.String)
        return HarloweValue.OfError($"{macroName} requires a String of link text as its first argument, got {value.Kind}");
      if (value.AsString.Length == 0)
        return HarloweValue.OfError(EmptyTextMessage);
      text = value.AsString;
      return null;
    }
  }
}

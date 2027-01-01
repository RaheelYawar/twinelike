using System;
using System.Collections.Generic;
using Harlowe.Runtime.Rendering;

namespace Harlowe.Runtime.Macros
{
  /// <summary>
  /// <c>(cycling-link: [Bind], ...String) -> Command</c>: a link that changes to
  /// the next string each time it's clicked, and after the last goes back to the
  /// first. <c>(seq-link:)</c>, also called <c>(sequence-link:)</c>, stops at the
  /// last, which shows as plain text. Follows <c>nextLabel</c> in reference's
  /// <c>ts/macrolib/commands.ts</c>, as measured on 3.3.9:
  /// <list type="bullet">
  /// <item>The bound variable gets each string as written. The link shows it as
  /// markup, which renders again each time it comes round.</item>
  /// <item>An empty string shows nothing, so there's no link left to click.</item>
  /// <item>With <c>2bind</c> it starts at the string the variable holds, and
  /// moves to the one it's set to. Any other value leaves it where it is.</item>
  /// <item>Once a <c>(seq-link:)</c> has reached its end, a <c>2bind</c> can
  /// still show an earlier link, but clicking that does nothing.</item>
  /// </list>
  ///
  /// <para>3.3.9 adds each string beside the last when <c>(append:)</c> or
  /// <c>(prepend:)</c> is attached. Here the link changes, as it does
  /// otherwise.</para>
  /// </summary>
  public class CyclingLinkMacro : IMacro, IControlMacro
  {
    private readonly bool _isSequence;

    public CyclingLinkMacro(bool isSequence, string name = null)
    {
      _isSequence = isSequence;
      Name = name ?? (isSequence ? "seq-link" : "cycling-link");
    }

    public string Name { get; }
    public int MinArgs => 2;
    public int MaxArgs => -1;

    HarloweValue ICommandCheck.Check(List<HarloweValue> args, MacroContext context)
    {
      string name = BuiltinCommands.CanonicalName(Name);
      bool bound = args[0].Kind == HarloweValueKind.VarBind;
      for (int i = bound ? 1 : 0; i < args.Count; i++)
      {
        var error = InputControls.CheckType(name, args, i, args[i].Kind == HarloweValueKind.String,
          i == 0 ? InputControls.BoundVariable + " or a string" : "a string");
        if (error != null) return error;
      }
      if (!bound && args[0].AsString.Length == 0)
        return HarloweValue.OfError($"The first string in a ({name}:) can't be empty.");
      if (bound && args.Count < 3)
        return HarloweValue.OfError($"I need two or more strings to {(_isSequence ? "sequence" : "cycle")} through, not just '{args[1].AsString}'.");
      return null;
    }

    public HarloweValue Invoke(List<HarloweValue> args, MacroContext context) => InputControls.Run(this, args, context);

    IInputControl IControlMacro.Make(List<HarloweValue> args, MacroContext context, Changer attached, out HarloweValue error)
    {
      var bind = args[0].Kind == HarloweValueKind.VarBind ? args[0].AsVarBind : null;
      var strings = new List<string>(args.Count);
      for (int i = bind == null ? 0 : 1; i < args.Count; i++) strings.Add(args[i].AsString);

      int first = 0;
      if (bind != null)
      {
        if (bind.IsTwoWay) first = Math.Max(0, IndexOf(strings, InputControls.Get(bind, context)));
        error = InputControls.Set(bind, HarloweValue.OfString(strings[first]), context);
        if (error != null) return null;
      }
      error = null;
      return new CyclingLink(strings, first, bind, _isSequence, attached);
    }

    private static int IndexOf(List<string> strings, HarloweValue value)
      => value.Kind == HarloweValueKind.String ? strings.IndexOf(value.AsString) : -1;

    /// <summary>
    /// One link. It sits in an anchor of its own, which each click renders the
    /// next string into, as for a <c>(link-rerun:)</c> whose hook holds its link.
    /// </summary>
    private sealed class CyclingLink : IInputControl, IFollowsVariable
    {
      private readonly List<string> _strings;
      private readonly VarBindValue _bind;
      private readonly bool _isSequence;
      private readonly bool _isVerbatim;
      private readonly List<StyleSpec> _styles;
      private int _index;

      private MacroContext _context;
      private Interaction _click;
      private RenderHookNode _anchor;

      public CyclingLink(List<string> strings, int index, VarBindValue bind, bool isSequence, Changer attached)
      {
        _strings = strings;
        _index = index;
        _bind = bind;
        _isSequence = isSequence;
        // Its other styles are already around the link, and stay there.
        _styles = attached?.TransitionLayers();
        _isVerbatim = attached != null && attached.IsVerbatim;
      }

      public bool DefersTransition => true;

      public RenderNode Place => _anchor;

      public void Show(MacroContext context)
      {
        _context = context;
        string text = _strings[_index];
        if (!(context.Output is RenderTreeBuilder builder))
        {
          if (text.Length > 0) BodyRenderer.PrintLabel(text, context.Output, context, _isVerbatim);
          return;
        }

        bool isNew = _click == null;
        if (isNew)
        {
          _click = new Interaction
          {
            Order = context.NextWrapOrder(),
            LabelTarget = true,
            Kind = InteractionKind.Click,
            Once = false,
            RevealMode = RevisionMode.Replace,
            RegionId = context.AllocateRegionId(),
            Styles = _styles,
            RenderDeferredHook = Advance,
          };
        }
        else if (_anchor != null)
        {
          _anchor.Children.Clear();
          _anchor.RevealRegionId = null;
        }
        // One that was off the page for a while may have been forgotten.
        if (context.IsPage(builder) && (isNew || !context.Interactions.Contains(_click)))
        {
          context.Interactions.Add(_click);
          // An empty string at the start leaves nothing for a 2bind to change, as measured.
          if (_bind != null && _bind.IsTwoWay && text.Length > 0) context.Follow(_bind, this);
        }
        _click.TempScopes = context.Store?.CaptureScopeChain();

        _anchor = builder.BeginAnchor(_click.RegionId);
        // A sequence that's over shows its last string again, which is no link.
        Write(builder, isLink: !_click.Inert);
        builder.EndAnchor();
      }

      /// <summary>A click: the next string, which the variable gets first.</summary>
      private void Advance(IRenderOutput output)
      {
        _index = (_index + 1) % _strings.Count;
        int shown = _index;
        bool isLink = !EndsHere();
        if (_bind != null)
        {
          var error = InputControls.Set(_bind, HarloweValue.OfString(_strings[shown]), _context);
          if (error != null)
          {
            output.Error(error.ErrorMessage);
            _anchor = null;
            return;
          }
        }
        // Setting it may already have moved a 2bind on, to the first of two equal strings.
        if (_index != shown) return;
        Write(output, isLink);
        if (_anchor != null) BodyRenderer.CollapseLabel(_anchor, _context);
      }

      /// <summary>True at the last string of a sequence, after which no click does anything.</summary>
      private bool EndsHere()
      {
        if (!_isSequence || _index < _strings.Count - 1) return false;
        _click.Inert = true;
        return true;
      }

      private void Write(IRenderOutput output, bool isLink)
      {
        string text = _strings[_index];
        if (text.Length == 0) return;
        if (isLink && output is RenderTreeBuilder builder)
          BodyRenderer.PlantLink(builder, _click.RegionId, text, false, _context, _isVerbatim);
        else
          BodyRenderer.PrintLabel(text, output, _context, _isVerbatim);
      }

      public void VariableWritten()
      {
        if (_anchor == null) return;
        int index = IndexOf(_strings, InputControls.Get(_bind, _context));
        // One that's hidden or gone from the page doesn't keep up, as measured.
        if (index < 0 || index == _index || !_context.IsOnPage(_anchor)) return;
        _index = index;
        bool isLink = !EndsHere();
        _context.RenderAside(_click.TempScopes, () => Changer.RenderInPlace(
          new List<Changer.RevisionTarget> { new Changer.RevisionTarget(_anchor, RevisionMode.Replace) },
          _styles, null, output => Write(output, isLink), _context.LiveRoot, _context));
        BodyRenderer.CollapseLabel(_anchor, _context);
      }
    }
  }
}
